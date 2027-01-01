// Tests for a Ski Bus Stop with one to four buses (SkiBusFleetRules) and for the places where they stand (SkiBusPlaceRules).
//   bus fleet    one bus gets the answers of SkiBusRideRules, in every state; the numbers of a sale
//   bus lead     the next run with seats, by hand
//   bus places   four buses at the curb of a road piece, never over its ends, never into each other; the way from the lane to the curb
//   bus powder   the early run of a powder day: its hours, and only the first of two buses takes it
//   bus village  weeks of a village with 1 to 4 buses: everybody comes home, no bus too many, and more buses bring more people

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Fleet = SkiResortMod.Systems.SkiBusFleetRules;
using Places = SkiResortMod.Systems.SkiBusPlaceRules;
using Plan = SkiResortMod.Systems.SkiBusPlanRules;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using Order = SkiResortMod.Systems.SkiBusRideRules.Order;

namespace ResortBatch
{
    public static class SkiBusFleetTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            OneBus();
            Evening();
            AtLodge();
            Neighbors();
            Starts();
            RoadCut();
            AfterLoad();
            Bought();
            Touching();
            Sale();
            Leads();
            AtTheCurb();
            ToTheCurb();
            Powder();
            Village();
            PowderVillages();
            FetchesLater();
        }

        /// <summary>A bus that goes up for guests at the hill never takes the seats of people who are on their way to it.</summary>
        private static void FetchesLater()
        {
            const string w = "bus fetch";
            foreach ((int people, double stuckAt) in new[] { (300, -1.0), (900, -1.0), (300, 5.5), (900, 5.5), (900, 7.5), (900, 10.5) })
                for (int owned = 2; owned <= 4; owned++)
                {
                    s_Emptied = s_Stranded = 0;
                    int most = 0, brought = 0, left = 0, stay = 0, together = 0, overlap = 0, noSeat = 0, own = 0, full = 0, late = 0, block = 0;
                    for (int city = 0; city < 12; city++)
                        Week(new Random(4400 + city), owned, 4, ref most, ref brought, ref left, ref stay, ref together, ref overlap, ref noSeat, ref own, ref full, ref late, ref block, villagers: people, stuckAt: stuckAt);
                    s_Check(s_Emptied == 0 && stay == 0, w, $"{people} people, {owned} buses, 60 days, {(stuckAt < 0.0 ? "nobody" : "5 guests")} at the hill in the morning: {s_Emptied} empty buses left {s_Stranded} people without the seat they had, {left} waited in vain, {own} went home from the hill another way, {brought / 60.0:F1} a day");
                }
        }

        private static void Powder()
        {
            const string w = "bus powder";
            Rides.RideTimes t = Rides.FromRoad(1.5 * 182.0), far = Rides.FromRoad(4.0 * 182.0);
            t.UpMorning = t.DownMorning = 1.5;
            Rides.Day usual = Rides.DayOf(true, 9.0, 16.5, t, true), day = Rides.DayOf(true, 9.0, 16.5, t, true, powder: true), early = Rides.Early(day);
            s_Check(usual.EarlyLeave == usual.FirstLeave && Rides.Early(usual).FirstLeave == usual.FirstLeave && day.FirstLeave == 7.0 && day.EarlyLeave == 6.0 && early.FirstLeave == 6.0 && early.Hold == 1.0 && day.Start == usual.Start - 1.0,
                    w, "the lifts open at 09:00, the ride takes 1.5 h: the first of two buses leaves at 06:00, the other at 07:00 as on every day");
            Rides.Day long1 = Rides.DayOf(true, 9.0, 16.5, far, true, powder: true);
            s_Check(long1.EarlyLeave == Rides.EarliestLeave && long1.FirstLeave == Rides.EarliestLeave, w, "a ride of 4 h: nobody leaves before 05:15");
            Rides.Day after = Rides.DayOf(true, 9.0, 16.5, t, true, powder: true, ranUp: true), late = Rides.DayOf(true, 9.0, 16.5, Rides.FromRoad(2.5 * 182.0), true, powder: true);
            s_Check(after.Hold == 3.0 && after.EarlyLeave == 6.0 && Rides.DayOf(true, 9.0, 16.5, t, true, ranUp: true).Hold == 1.5 && late.EarlyLeave == late.FirstLeave && late.Hold == 1.5, w,
                    "after the early run the others wait twice as long. With a ride of 2.5 h its bus could not go again, so there is none");
            s_Check(Fleet.HasEarlyRun(2, 4) && Fleet.HasEarlyRun(4, 2) && !Fleet.HasEarlyRun(1, 4) && !Fleet.HasEarlyRun(4, 1) && !Fleet.HasEarlyRun(4, 4, 2), w, "one bus, one place or a route of two stops: no early run");

            Fleet.Bus first = new Fleet.Bus { Where = Plan.At.Stop, Able = true, Loads = true, HasPlace = true, CanStand = true, Up = 10, Stood = 5.0 }, second = first;
            second.Loads = false;
            second.Up = 0;
            var one = new List<Fleet.Bus> { first };
            var two = new List<Fleet.Bus> { first, second };
            var nobody = new Rides.People { Seats = 80 };
            var coming = new Rides.People { Seats = 80, Coming = 5 };
            Order At(Rides.Day d, double hour, Rides.People people, List<Fleet.Bus> buses, int its, bool ranUp = false) => Fleet.Decide(d, t, hour, ranUp, people, default, buses, its, true, out _);
            s_Check(At(day, 5.9, nobody, two, 0) == Order.Hold && At(day, 6.0, nobody, two, 0) == Order.Go && At(day, 6.5, coming, two, 0) == Order.Hold && At(day, 7.0, coming, two, 0) == Order.Go, w,
                    "it leaves when all are aboard, and waits for the others until 07:00 at most");
            s_Check(At(usual, 6.5, nobody, two, 0) == Order.Hold && At(day, 6.5, nobody, one, 0) == Order.Hold && At(day, 6.5, nobody, two, 1) == Order.Hold, w, "not on another day, not a lone bus, not the second one");
            first.Up = 0;
            two[0] = first;
            s_Check(At(day, 6.5, nobody, two, 0) == Order.Hold && At(day, 7.0, nobody, two, 0) == Order.Hold && At(day, 7.0, new Rides.People { Seats = 80, Waiting = 1 }, two, 0) == Order.Hold, w, "an empty one does not leave early, and never without a guest");
            first.Up = 0;
            first.Where = Plan.At.Hill;
            two[0] = first;
            second.Loads = true;
            two[1] = second;
            Order Hill(Rides.Day d, double hour, bool ranUp, Rides.Home home) => Fleet.Decide(d, t, hour, ranUp, nobody, home, two, 0, true, out _);
            var skiing = new Rides.Home { Skiing = 40, Seats = 80 };
            s_Check(Hill(after, 8.0, true, skiing) == Order.Go && Hill(usual, 8.0, true, skiing) == Order.Hold && Hill(after, 10.0, true, skiing) == Order.Hold && Hill(after, 8.0, true, new Rides.Home { Skiing = 40, Ready = 1, Waiting = 1, Seats = 80 }) == Order.Hold, w,
                    "the early bus goes down again at once, but not on another day, not after 10:00 and not while a guest waits for the way home");
        }

        private static void OneBus()
        {
            const string w = "bus fleet";
            var random = new Random(4201);
            int wrong = 0, parked = 0, go = 0, remove = 0, due = 0;
            var buses = new List<Fleet.Bus>();
            const int states = 200000;
            for (int i = 0; i < states; i++)
            {
                double way = 0.1 + 2.0 * random.NextDouble(), hour = 24.0 * random.NextDouble(), stood = 3.0 * random.NextDouble();
                Rides.RideTimes t = Rides.FromRoad(way * 182.0);
                Rides.Day d = Rides.DayOf(random.Next(6) != 0, 9.0, random.Next(3) == 0 ? 22.0 : 16.5, t, random.Next(2) == 0);
                bool ranUp = random.Next(2) == 0, atStop = random.Next(2) == 0, canStand = random.Next(4) != 0;
                int aboard = random.Next(4) == 0 ? random.Next(81) : 0;
                var people = new Rides.People { Waiting = Some(random), Coming = Some(random), Asking = Some(random), Seats = 80, Fetch = Some(random) };
                var home = new Rides.Home { Waiting = people.Fetch, Skiing = Some(random), Seats = 80, Longest = 8.0 * random.NextDouble() };
                home.Ready = home.Waiting + (atStop ? 0 : aboard);
                people.Up = home.Ready + home.Skiing;
                buses.Clear();
                bool asked = people.Any || !ranUp && d.Runs && hour >= d.Start && hour < d.LastBus;
                bool isDue = Fleet.Due(d, t, hour, ranUp, people, new Rides.Home { Ready = home.Waiting, Waiting = home.Waiting, Skiing = home.Skiing, Seats = 80, Longest = home.Longest }, buses, true);
                home.Ready = home.Waiting;
                wrong += isDue != (Rides.Due(d, t, hour, ranUp, people.Any, home) || d.Runs && !home.Any) ? 1 : 0;
                due += isDue ? 1 : 0;
                home.Ready = home.Waiting + (atStop ? 0 : aboard);
                buses.Add(new Fleet.Bus { Where = atStop ? Plan.At.Stop : Plan.At.Hill, Able = true, Loads = true, HasPlace = true, CanStand = canStand, Up = atStop ? aboard : 0, Home = atStop ? 0 : aboard, Stood = stood });
                Order got = Fleet.Decide(d, t, hour, ranUp, people, home, buses, 0, true, out bool parks), want;
                Rides.People alone = people;
                alone.Aboard = atStop ? aboard : 0;
                bool parksAlone = atStop && Rides.Parks(d, t, hour, ranUp, alone);
                want = parksAlone ? Order.Hold : atStop ? Rides.AtStop(d, t, hour, stood, alone, ranUp) : Rides.AtHill(d, t, hour, stood, canStand, asked, home);
                wrong += got != want || parks != parksAlone || Fleet.CallsAll(d, t, hour, home, buses, 0) != Rides.CallsAll(d, t, hour, home) ? 1 : 0;
                parked += parks ? 1 : 0;
                go += got == Order.Go ? 1 : 0;
                remove += got == Order.Remove ? 1 : 0;
            }
            s_Check(wrong == 0 && parked > 1000 && go > 10000 && remove > 1000 && due > 10000, w,
                    $"{states} states of a stop with one bus: {wrong} answers are not those of the timetable ({go} go, {remove} remove, {parked} park, {due} new ones)");
        }

        /// <summary>From the last ride of an evening, across midnight, to the first run: every bus that finds a place at the stop is there, also when each ride
        /// takes hours longer than it should.</summary>
        private static void Evening()
        {
            const string w = "bus evening";
            int late = 0, block = 0, wrong = 0, evenings = 0;
            double last = 0.0;
            var random = new Random(4204);
            var none = new Rides.People { Seats = 80 };
            var nobody = new Rides.Home { Seats = 80 };
            for (int i = 0; i < 4000; i++)
            {
                Rides.RideTimes t = Rides.FromRoad((0.2 + 1.8 * random.NextDouble()) * 182.0);
                Rides.Day day = Rides.DayOf(true, 9.0, 16.5, t, true);
                int owned = 1 + random.Next(4), places = 1 + random.Next(4), there = random.Next(Math.Min(owned, places) + 1), atLodge = random.Next(owned - there + 1);
                var buses = new List<Fleet.Bus>();
                var left = new List<double>();
                for (int k = 0; k < there + atLodge; k++)
                {
                    buses.Add(At(k < there ? Plan.At.Stop : Plan.At.Hill, 0, 0, k == 0 || k == there));
                    left.Add(0.0);
                }
                double jam = 5.0 * random.NextDouble(), started = -10.0;
                for (double at = day.LastBus; at < 24.0 + day.FirstLeave; at += 0.05)
                {
                    double hour = at % 24.0;
                    bool ranUp = at < 24.0;
                    for (int k = 0; k < buses.Count; k++)
                    {
                        Fleet.Bus b = buses[k];
                        b.Stood = b.Where == Plan.At.Down ? at - left[k] : 1.0;
                        if (b.Where == Plan.At.Down && b.Stood >= t.Night + jam)
                        {
                            b.Where = Plan.At.Stop;
                            last = Math.Max(last, at);
                        }
                        buses[k] = b;
                    }
                    bool free = buses.FindAll(b => b.Where != Plan.At.Hill).Count < places;
                    int goes = -1;
                    if (buses.Count < owned && Fleet.Due(day, t, hour, ranUp, none, nobody, buses, free))
                    {
                        goes = buses.Count;
                        buses.Add(default);
                        left.Add(0.0);
                    }
                    for (int k = 0; k < buses.Count && goes < 0; k++)
                        if (buses[k].Where == Plan.At.Hill && Fleet.Decide(day, t, hour, ranUp, none, nobody, buses, k, free, out _) == Order.Go)
                            goes = k;
                    if (goes < 0)
                        continue;
                    buses[goes] = At(Plan.At.Down);
                    left[goes] = at;
                    block += at - started < Fleet.Gap - 1e-9 ? 1 : 0;
                    started = at;
                }
                evenings++;
                late += buses.FindAll(b => b.Where == Plan.At.Down).Count;
                wrong += buses.FindAll(b => b.Where != Plan.At.Hill).Count != Math.Min(owned, places) ? 1 : 0;
            }
            s_Check(late == 0 && wrong == 0 && block == 0, w, $"{evenings} evenings with 1 to 4 buses, rides up to 5 hours too long: {late} buses still on the way at the first run, {wrong} times not as many as places, {block} left as a block, the last one was there at {Rides.Clock(last)}");
            Rides.RideTimes near = Rides.FromRoad(182.0);
            Rides.Day open = Rides.DayOf(true, 9.0, 16.5, near, true), closed = Rides.DayOf(false, 9.0, 16.5, near, true);
            bool Due(Rides.Day day, int guests, bool free, params Fleet.Bus[] on) => Fleet.Due(day, near, 12.0, true, none, new Rides.Home { Skiing = guests, Seats = 80 }, on, free);
            s_Check(Due(open, 0, true) && Due(open, 80, true, At(Plan.At.Hill)) && Due(open, 150, true, At(Plan.At.Hill), At(Plan.At.Up)), w, "bought at noon: it starts at once when the other buses have seats for all guests at the hill");
            s_Check(!Due(open, 81, true, At(Plan.At.Hill)) && !Due(open, 10, true, At(Plan.At.Stop)) && !Due(open, 0, false) && !Due(closed, 0, true), w, "not when a guest needs it, without a place at the stop, or in a closed area");
        }

        private static void Neighbors()
        {
            const string w = "bus places";
            s_Check(Places.Overlap(0f, 12f) && Places.Overlap(12.5f, 12f) && !Places.Overlap(12f + Places.GapM, 12f), w, "two buildings on one curb: no bus in another one, and the next place is free");
            s_Check(Places.IsLevel(0f, 3f) && Places.IsLevel(90f, -12f) && !Places.IsLevel(0f, 6f) && !Places.IsLevel(5f, -8f), w, "a street on a slope is a way on, a bridge overhead or a road below is not");
        }

        private static void AtLodge()
        {
            const string w = "bus at the lodge";
            s_Check(Rides.IsAtLodge(30.0, 7000.0) && Rides.IsAtLodge(500.0, 501.0), w, "a shop next to the lodge does not cost the ride home");
            s_Check(!Rides.IsAtLodge(501.0, 7000.0) && !Rides.IsAtLodge(300.0, 200.0) && !Rides.IsAtLodge(double.NaN, 7000.0), w, "too far away, or nearer the stop: he is gone");
        }

        private static int Some(Random random) => random.Next(2) == 0 ? 0 : random.Next(120);

        private static Fleet.Bus At(Plan.At where, int up = 0, int home = 0, bool loads = false, double rest = 0.0) =>
            new Fleet.Bus { Where = where, Able = true, HasPlace = true, CanStand = true, Up = up, Home = home, Loads = loads, Rest = rest };

        private static void Sale()
        {
            const string w = "bus fleet";
            s_Check(Fleet.Owned(0) == 1 && Fleet.Owned(-7) == 1 && Fleet.Owned(1) == 1 && Fleet.Owned(4) == 4 && Fleet.Owned(99) == 4, w, "1 to 4 buses, whatever the save says");
            s_Check(Fleet.MostOwned(2, 1) == 2 && Fleet.MostOwned(0, 1) == 1 && Fleet.MostOwned(1, 3) == 3 && Fleet.MostOwned(4, 1) == 4, w, "no more buses than places at the curb, and never fewer than it has");
            var full = new List<Fleet.Bus> { At(Plan.At.Hill, 0, 12, true), At(Plan.At.Down, 0, 40), At(Plan.At.Up) };
            s_Check(Fleet.Leaves(full, 1, 0, 0) == -1, w, "a sold bus with people in it, or on the road, stays");
            var ends = new List<Fleet.Bus> { At(Plan.At.Stop, 0, 0, true), At(Plan.At.Stop), At(Plan.At.Hill, 0, 0, true), At(Plan.At.Hill) };
            s_Check(Fleet.Leaves(ends, 4, 0, 0) == -1 && Fleet.Leaves(ends, 3, 0, 0) == 3, w, "the empty one at the hill that takes nobody goes first");
            ends.RemoveAt(3);
            s_Check(Fleet.Leaves(ends, 2, 0, 0) == 1, w, "then the one that waits behind another at the stop");
            var loaders = new List<Fleet.Bus> { At(Plan.At.Stop, 0, 0, true), At(Plan.At.Hill, 0, 0, true) };
            s_Check(Fleet.Leaves(loaders, 1, 3, 0) == 1 && Fleet.Leaves(loaders, 1, 0, 3) == 0 && Fleet.Leaves(loaders, 1, 3, 3) == -1 && Fleet.Leaves(loaders, 1, 0, 0) == 1, w,
                    "a bus that people are on the way to stays, the other one goes");
            loaders[0] = At(Plan.At.Down, 0, 40);
            s_Check(Fleet.Leaves(loaders, 1, 0, 0) == -1, w, "the bus that takes people stays while the other one is on the road");
            var order = new List<int> { 1, 0, 2 };
            var stop = new List<Fleet.Bus> { At(Plan.At.Stop), At(Plan.At.Stop, 0, 30), At(Plan.At.Stop) };
            s_Check(Fleet.Loader(stop, order, Plan.At.Stop) == 0 && Fleet.Loader(stop, order, Plan.At.Hill) == -1, w, "people still get off the first one: the next one loads");
            stop[2] = At(Plan.At.Stop, 5);
            s_Check(Fleet.Loader(stop, order, Plan.At.Stop) == 2, w, "a bus that has begun to load goes on");
            Fleet.Bus broken = stop[2];
            broken.Able = false;
            stop[2] = broken;
            s_Check(Fleet.Loader(stop, order, Plan.At.Stop) == 0 && Fleet.Loader(new List<Fleet.Bus> { broken }, new List<int> { 0 }, Plan.At.Stop) == 0, w, "a bus that cannot drive takes people only when it is alone");
            Rides.RideTimes t = Rides.FromRoad(182.0);
            Rides.Day day = Rides.DayOf(true, 9.0, 16.5, t, true);
            var none = new Rides.People { Seats = 80 };
            var ready = new Rides.Home { Ready = 25, Waiting = 25, Seats = 80, Longest = 0.1 };
            bool Due(params Fleet.Bus[] on) => Fleet.Due(day, t, 16.0, true, none, ready, on, false);
            s_Check(Due(At(Plan.At.Down, 0, 80)) && Due(At(Plan.At.Down)), w, "25 people left at the lodge and the only bus drives down: a second one comes");
            s_Check(!Due(At(Plan.At.Up)) && !Due(At(Plan.At.Stop)) && !Due(At(Plan.At.Hill, 0, 50)) && Due(At(Plan.At.Hill, 0, 60)), w, "seats that they can still get: on the way up, at the stop, 30 of 80 at the lodge. Not 20");
        }

        private static void Leads()
        {
            const string w = "bus lead";
            var p = new Rides.People { Waiting = 20, Coming = 30, Seats = 80 };
            var one = new List<Fleet.Bus> { At(Plan.At.Stop, 10, 0, true) };
            Fleet.Lead l = Fleet.LeadOf(p, one, 1, 0, 1000, true);
            s_Check(l.Where == Plan.At.Stop && l.Bus == 0 && l.Seats == 20 && l.MoreSeats == 0, w, "one bus at the stop: 80 seats less 10 aboard, 20 at the stop and 30 on the way");
            l = Fleet.LeadOf(p, one, 3, 0, 1000, true);
            s_Check(l.Seats == 20 && l.MoreSeats == 160 && Fleet.LeadOf(p, one, 3, 0, 1000, false).MoreSeats == 0 && Fleet.LeadOf(p, one, 3, 0, 60, true).MoreSeats == 40, w,
                    "two more owned: 160 later seats, none when it is too late for another ride, and never more than come home");
            var two = new List<Fleet.Bus> { At(Plan.At.Down, 0, 0, false, 1.5), At(Plan.At.Stop, 60, 0, true), At(Plan.At.Down, 0, 0, false, 0.5) };
            l = Fleet.LeadOf(p, two, 3, 1, 1000, true);
            s_Check(l.Where == Plan.At.Down && l.Bus == 2 && l.Seats == 50 && l.MoreSeats == 80, w, "the bus at the stop is taken: the next one on the way down, half an hour away");
            l = Fleet.LeadOf(new Rides.People { Waiting = 120, Seats = 80 }, two, 3, 1, 1000, true);
            s_Check(l.Bus == 0 && l.Seats == 60 && l.MoreSeats == 0, w, "that one is taken too: the one after it");
            l = Fleet.LeadOf(p, new List<Fleet.Bus>(), 1, -1, 1000, true);
            s_Check(l.Where == Plan.At.None && l.Bus == -1 && l.Seats == 30, w, "no bus on the road");
            l = Fleet.LeadOf(p, new List<Fleet.Bus> { At(Plan.At.Up), At(Plan.At.Hill) }, 2, -1, 1000, true);
            s_Check(l.Where == Plan.At.Hill && l.Bus == 1 && l.Seats == 30 && l.MoreSeats == 80, w, "the one at the hill is sooner back than the one on the way up");
        }

        private static void AtTheCurb()
        {
            const string w = "bus places";
            var at = new float[Fleet.MaxBuses];
            s_Check(Places.Along(40f, 80f, 12.3f, at) == 4 && at[0] == 40f && at[1] == 25f && at[2] == 10f && at[3] == 55f, w, "80 m of road with the lot in the middle: all four, at 40, 25, 10 and 55 m");
            s_Check(Places.Along(15f, 30f, 12.3f, at) == 1 && Places.Along(20f, 45f, 12.3f, at) == 2 && Places.Along(10f, 60f, 12.3f, at) == 3, w, "30 m: one bus. 45 m: two. A lot near a crossing: three on 60 m");
            s_Check(Places.Along(1f, 60f, 12.3f, at) == 3 && Math.Abs(at[0] - 8.15f) < 0.01f && Places.Along(3f, 12f, 12.3f, at) == 1 && at[0] == 6f, w, "a lot at a crossing: the first bus keeps off it. A road shorter than a bus: its middle");
            var random = new Random(4202);
            int over = 0, close = 0;
            var count = new int[5];
            for (int i = 0; i < 100000; i++)
            {
                float lane = 200f * (float)random.NextDouble(), front = lane * (float)random.NextDouble(), bus = 12.3f + 6f * (float)random.NextDouble();
                int n = Places.Along(front, lane, bus, at);
                count[n]++;
                for (int a = 0; a < n; a++)
                {
                    over += lane >= bus + 2f * Places.MarginM && (at[a] - bus * 0.5f < Places.MarginM - 0.01f || at[a] + bus * 0.5f > lane - Places.MarginM + 0.01f) ? 1 : 0;
                    for (int b = 0; b < a; b++)
                        close += Math.Abs(at[a] - at[b]) < bus + 2f ? 1 : 0;
                }
            }
            s_Check(over == 0 && close == 0 && count[1] > 1000 && count[4] > 1000, w, $"100,000 road pieces up to 200 m: {over} buses over an end, {close} into each other (1 to 4 places: {count[1]}, {count[2]}, {count[3]}, {count[4]})");
            s_Check(Places.Along(float.NaN, 50f, 12.3f, at) == 1 && Places.Along(20f, float.NaN, 12.3f, at) == 1 && Places.Along(20f, 50f, 0f, at) == 1, w, "a road or a bus that cannot be measured: one place");
            s_Check(Math.Abs(Places.Side(3.4f, 2.6f) - 2f) < 0.01f && Math.Abs(Places.Side(1.5f, 2.6f) - 0.1f) < 0.01f, w, "beside a parking lane: 2 m out of the lane. Without one: in the lane, its side at the curb");
            s_Check(Math.Abs(Places.PullIn(0.5f, 0f, 1f, 80f, 8f) - 0.4f) < 0.001f && Math.Abs(Places.PullIn(0.5f, 1f, 0f, 80f, 8f) - 0.6f) < 0.001f &&
                    Places.PullIn(0.5f, 0.7f, 1f, 80f, 8f) == 0.7f && Places.PullIn(0.05f, 0f, 1f, 80f, 8f) == 0f, w, "off the lane 8 m before the place, in both directions, never back");
            s_Check(Places.Covers(0.6f, 0.4f, 60f, 0.3f, out byte start, out byte end) && start == 102 && end == 153 && !Places.Covers(1f, 1f, 60f, 0.3f, out start, out end), w, "the part of a parking lane under a bus, in either direction of that lane");
        }

        /// <summary>From the lane to the curb, from every start: the bus ends in the exact pose, and no corner of it gets over the curb on a normal way.</summary>
        private static void ToTheCurb()
        {
            const string w = "bus places";
            const float bus = 12.3f, dt = 4f / 15f;
            var random = new Random(4203);
            int late = 0, over = 0, fast = 0, jumps = 0, slanted = 0, moved = 0;
            double longest = 0.0, most = 0.0;
            const int ways = 20000;
            for (int i = 0; i < ways; i++)
            {
                bool normal = i % 4 != 0;   // else from anywhere: a save, a short way, past the place, across
                float reach = 6f + 8f * (float)random.NextDouble();
                var p = new Places.Pose
                {
                    AheadM = normal ? reach * (0.9f + 0.2f * (float)random.NextDouble()) : 40f * (float)random.NextDouble() - 20f,
                    SideM = normal ? 0.1f + 3.4f * (float)random.NextDouble() : 16f * (float)random.NextDouble() - 8f,
                    Turn = normal ? 0.1f * (float)random.NextDouble() - 0.05f : 3f * (float)random.NextDouble() - 1.5f,
                    Speed = 12f * (float)random.NextDouble(),
                };
                float half = bus * 0.5f;
                if (normal)
                    p.Turn = Math.Min(p.Turn, p.SideM / half);
                int steps = 0;
                for (; steps < 400 && !p.There; steps++)
                {
                    Places.Pose next = Places.Next(p, reach, bus, 2f, 4f, dt);
                    fast += next.Speed > Math.Max(Places.MostSpeed * 1.4f, 1f) ? 1 : 0;
                    if (!next.There)
                        jumps += Math.Abs(next.Turn - p.Turn) > Places.MostTurn * dt * 3f && normal ? 1 : 0;
                    if (normal && !next.There)
                    {
                        over += next.SideM - half * Math.Sin(next.Turn) < -0.02 || next.SideM < -0.02f || next.SideM > p.SideM + 0.001f || next.AheadM > p.AheadM + 0.001f ? 1 : 0;
                        most = Math.Max(most, next.Turn);
                    }
                    p = next;
                }
                late += p.There ? 0 : 1;
                slanted += p.There && (p.Turn != 0f || p.SideM != 0f || p.AheadM != 0f) ? 1 : 0;
                moved += Places.Next(new Places.Pose(), reach, bus, 2f, 4f, dt).Speed != 0f ? 1 : 0;
                longest = Math.Max(longest, steps * dt);
            }
            s_Check(late == 0 && slanted == 0 && moved == 0, w, $"{ways} ways to a place: {late} never end, {slanted} end out of the pose, a bus in its pose stays; the longest takes {longest:F0} s");
            s_Check(over == 0 && fast == 0 && jumps == 0 && most > 0.1 && most < 0.75, w, $"out of the lane: {over} steps over the curb or back, {fast} too fast, {jumps} jerks; the bus turns {most * 57.3:F0} degrees at most");
        }

        private sealed class Man
        {
            public int State;        // 0 at home, 1 walks to the stop, 2 waits there, 3 rides up, 4 skis, 5 waits for a ride home, 6 rides home, 7 home, 8 walked home from the stop
            public double Walk, Wakes, Bed, At, Until;
            public Car In;
        }

        private sealed class Car
        {
            public bool Down, AtEnd;
            public double Since, LoadsSince, Arrives;
            public bool HasPlace;
            public int Id, Up, Home;
        }

        /// <summary>A village of 900 people 1.5 hours away, 5 days for each number of buses and of places. Every person plans, walks, rides, skis and
        /// comes home by the rules that the game uses.</summary>
        private static void Village()
        {
            const string w = "bus village";
            var byBuses = new int[5];
            foreach (int places in new[] { 4, 1 })
                for (int owned = 1; owned <= 4; owned++)
                {
                    int most = 0, brought = 0, left = 0, stay = 0, together = 0, overlap = 0, noSeat = 0, own = 0, full = 0, late = 0, block = 0;
                    for (int city = 0; city < 12; city++)
                        Week(new Random(4300 + city), owned, places, ref most, ref brought, ref left, ref stay, ref together, ref overlap, ref noSeat, ref own, ref full, ref late, ref block);
                    if (places == 4)
                        byBuses[owned] = brought;
                    s_Check(most <= owned && stay == 0 && together == 0 && overlap == 0 && full == 0 && own * 50 <= brought, w,
                            $"{owned} bus(es), {places} place(s): {brought / 60} people a day, {noSeat / 60} without a seat, at most {most} on the road, {stay} not home at the end, {own} went home by other ways, {left} walked home from the stop, " +
                            $"{together} left less than a quarter of an hour after another with people, {overlap} buses too many at the stop, {full} too full");
                    s_Check(late == 0 && block == 0, w, $"{owned} bus(es), {places} place(s): {late} are not at the stop when the first one can leave, {block} came as a block");
                    int snow = 0;
                    stay = own = full = late = 0;
                    for (int city = 0; city < 12; city++)
                        Week(new Random(4300 + city), owned, places, ref most, ref snow, ref left, ref stay, ref together, ref overlap, ref noSeat, ref own, ref full, ref late, ref block, powder: true);
                    s_Check(stay == 0 && full == 0 && late == 0 && own * 50 <= snow && snow >= brought, w,
                            $"{owned} bus(es), {places} place(s) on powder days: {snow / 60} people a day (else {brought / 60}), {stay} not home at the end, {own} went home by other ways, {late} buses are not at the stop in time");
                }
            StartsAtStop();
            s_Check(byBuses[2] > byBuses[1] * 1.7 && byBuses[3] > byBuses[2] * 1.2 && byBuses[4] > byBuses[3], w, $"more buses bring more people: {byBuses[1] / 60}, {byBuses[2] / 60}, {byBuses[3] / 60} and {byBuses[4] / 60} a day");
        }

        /// <summary>The same village with new buses that begin at the stop.</summary>
        private static void StartsAtStop()
        {
            const string w = "bus village";
            foreach (double ride in new[] { 0.7, 1.5, 2.5 })
                for (int owned = 1; owned <= 4; owned++)
                {
                    int[] brought = new int[2], stay = new int[2];
                    int most = 0, left = 0, together = 0, overlap = 0, noSeat = 0, own = 0, full = 0, late = 0, block = 0;
                    for (int hill = 0; hill < 2; hill++)
                        for (int city = 0; city < 12; city++)
                            Week(new Random(4300 + city), owned, 4, ref most, ref brought[hill], ref left, ref stay[hill], ref together, ref overlap, ref noSeat, ref own, ref full, ref late, ref block, ride: ride, fromHill: hill == 1);
                    s_Check(most <= owned && stay[0] == 0 && together == 0 && overlap == 0 && full == 0 && late == 0 && brought[0] >= brought[1] * 0.98, w,
                            $"a ride of {ride} h, {owned} bus(es) that begin at the stop: {brought[0] / 60.0:F1} people a day (from the hill {brought[1] / 60.0:F1}), {stay[0]} not home at the end, {late} buses late in the morning, {full} too full");
                }
        }

        private static void Starts()
        {
            const string w = "bus start";
            Rides.RideTimes t = Rides.FromRoad(182.0);
            Rides.Day open = Rides.DayOf(true, 9.0, 16.5, t, true), closed = Rides.DayOf(false, 9.0, 16.5, t, true);
            Fleet.Start Now(Rides.Day day, double hour, int asking, int skiing, int ready, int inLodge, bool own, params Fleet.Bus[] on) =>
                Fleet.StartNow(day, t, hour, hour >= 10.0, new Rides.People { Asking = asking, Seats = 80 }, new Rides.Home { Skiing = skiing, Ready = ready, Waiting = ready, Seats = 80, Longest = ready > 0 ? 0.1 : 0.0 }, on, inLodge, true, own);
            bool all = true;
            for (double hour = 0.0; hour < 24.0; hour += 0.25)
                all &= Now(open, hour, 0, 0, 0, 0, true) == Fleet.Start.Stop && Now(closed, hour, 0, 0, 0, 0, true) == Fleet.Start.None;
            s_Check(all, w, "a new stop has its bus at any hour of a day in the season, and none while the ski area is closed");
            s_Check(Now(open, 12.0, 0, 80, 0, 0, true, At(Plan.At.Hill)) == Fleet.Start.Stop && Now(open, 12.0, 0, 81, 0, 0, true, At(Plan.At.Hill)) == Fleet.Start.Stop &&
                    Now(open, 12.0, 0, 80, 0, 0, true, At(Plan.At.Down)) == Fleet.Start.Stop && Now(open, open.LastBus - 0.5, 0, 80, 0, 0, true, At(Plan.At.Down)) == Fleet.Start.Stop, w,
                    "a bought bus stands at the stop when the others take every guest home, or it is there in time itself");
            s_Check(Now(open, open.LastBus - 0.5, 0, 81, 0, 0, true, At(Plan.At.Hill)) == Fleet.Start.None && Now(open, 12.0, 0, 20, 0, 0, true) == Fleet.Start.None, w, "it waits for its need when guests at the hill would have no other way home");
            s_Check(Now(open, 12.0, 0, 0, 20, 0, true) == Fleet.Start.Hill && Now(open, 21.0, 0, 0, 20, 0, true) == Fleet.Start.Hill && Now(closed, 12.0, 0, 0, 20, 0, true) == Fleet.Start.Hill, w,
                    "guests who wait at the hill and no bus on the road: it comes from there");
            s_Check(Now(open, 9.0, 30, 81, 0, 0, true, At(Plan.At.Hill)) == Fleet.Start.Stop, w, "people at the stop who want to go up");
            s_Check(Now(open, 12.0, 0, 0, 0, 1, true) == Fleet.Start.Hill && Now(open, 12.0, 0, 0, 0, 0, false) == Fleet.Start.Hill, w, "one that waits in the lodge, or a stop without a place where it can begin: from the hill");
        }

        /// <summary>A road is cut and repaired. A bus that starts at the stop needs no search, so the stop has to ask for one.</summary>
        private static void RoadCut()
        {
            const string w = "bus road";
            var roads = new Fleet.Roads();
            bool Asks(Fleet.Start at, bool up) => roads.Search(at, out bool way) && way == up;
            s_Check(!roads.None && !roads.Search(Fleet.Start.Stop, out _) && !roads.Search(Fleet.Start.None, out _) && Asks(Fleet.Start.Hill, false), w, "a new bus at the stop needs no search, one from the hill does");
            // the road is cut while the bus is in town: it is removed on its way up
            roads.Lost(up: true);
            s_Check(!roads.None && Asks(Fleet.Start.Stop, true), w, "no new bus stands at the stop before a road to the hill is found");
            roads.Failed(up: true);
            s_Check(roads.None && !roads.NoneDown && Asks(Fleet.Start.Stop, true) && Asks(Fleet.Start.None, true), w, "the hub says that no road leads there, and the search goes on");
            s_Check(Asks(Fleet.Start.Hill, false), w, "a bus for the guests at the hill needs the way down only");
            roads.Found(up: false);
            s_Check(roads.None, w, "the way down is no way up");
            roads.Found(up: true);
            s_Check(!roads.None && !roads.Search(Fleet.Start.Stop, out _), w, "the road is repaired: the next bus starts at the stop");
            // the road is cut while guests are at the hill
            roads.Failed(up: false);
            s_Check(roads.None && roads.NoneDown && Asks(Fleet.Start.None, false), w, "no road home: also a stop that has all its buses looks again");
            roads.Found(up: false);
            s_Check(!roads.None && !roads.NoneDown, w, "the road is repaired, or a bus has come home: the hub says nothing more");
            // the search finds what the bus has not found
            roads.Lost(up: false);
            s_Check(Asks(Fleet.Start.Stop, false), w, "a bus was removed on its way down: that way is searched");
            roads.Found(up: false);
            s_Check(!roads.Search(Fleet.Start.Stop, out _), w, "one road found is enough");
        }

        private static void AfterLoad()
        {
            const string w = "bus load";
            Rides.Day day = Rides.DayOf(true, 9.0, 16.5, Rides.FromRoad(273.0), true);
            Fleet.Bus up = At(Plan.At.Up), empty = At(Plan.At.Up);
            up.Up = 12;
            Rides.Home nobody = new Rides.Home { Seats = 80 }, skis = new Rides.Home { Seats = 80, Skiing = 30 };
            s_Check(Fleet.HasRunUp(day, 8.8, nobody, new[] { up }) && Fleet.HasRunUp(day, 9.8, skis, new Fleet.Bus[0]), w, "people on their way up, or at the hill: today's first run has left, no jam has cost it");
            s_Check(!Fleet.HasRunUp(day, 8.8, nobody, new[] { empty }) && !Fleet.HasRunUp(day, 2.0, skis, new[] { up }) && !Fleet.HasRunUp(day, 23.5, skis, new[] { up }), w, "not for an empty bus, or in the night");
            s_Check(Fleet.InLodge(1, 1, 1) == 0 && Fleet.InLodge(1, 2, 1) == 1 && Fleet.InLodge(3, 2, 0) == 2 && Fleet.InLodge(1, 1, 2) == 0, w, "a sold bus does not wait in the lodge");
        }

        /// <summary>A second to fourth bus bought in the middle of a day, with the first one's guests at the hill.</summary>
        private static void Bought()
        {
            const string w = "bus village";
            foreach (double ride in new[] { 0.7, 1.5, 2.5 })
                foreach (double hour in new[] { 6.0, 10.0, 13.0, 16.0, 19.0 })
                {
                    int most = 0, brought = 0, left = 0, stay = 0, together = 0, overlap = 0, noSeat = 0, own = 0, full = 0, late = 0, block = 0;
                    s_Waited = 0.0;
                    for (int city = 0; city < 12; city++)
                        Week(new Random(4300 + city), 2 + city % 3, 4, ref most, ref brought, ref left, ref stay, ref together, ref overlap, ref noSeat, ref own, ref full, ref late, ref block, ride: ride, fromHill: false, boughtAt: hour);
                    s_Check(stay == 0 && full == 0 && own * 50 <= brought && s_Waited < 0.2, w, $"a ride of {ride} h, more buses bought at {hour:F0}:00: they are there after {s_Waited:F1} h at most, {stay} guests not home at the end, {own} went home by other ways");
                }
        }

        private static double s_Waited;
        private static int s_Emptied, s_Stranded;   // buses that left the stop empty although people on their way there have no other seat, and those people

        private static void Touching()
        {
            const string w = "bus start";
            Places.Body Of(double x, double z, double degrees, float longM, float wideM, float y = 0f) => new Places.Body
            {
                X = (float)x, Y = y, Z = (float)z, AheadX = (float)Math.Sin(degrees * Math.PI / 180.0), AheadZ = (float)Math.Cos(degrees * Math.PI / 180.0), HalfM = longM * 0.5f, HalfWideM = wideM * 0.5f,
            };
            Places.Body bus = Of(0, 0, 0, 12f, 2.5f);
            s_Check(Places.Touch(bus, Of(1, 5, 0, 4.5f, 1.8f)) && Places.Touch(bus, Of(0, 0, 90, 4.5f, 1.8f)) && Places.Touch(bus, Of(2.0, 0, 0, 4.5f, 1.8f)), w, "a car in it");
            s_Check(!Places.Touch(bus, Of(3.0, 0, 0, 4.5f, 1.8f)) && !Places.Touch(bus, Of(0, 9, 0, 4.5f, 1.8f)) && !Places.Touch(bus, Of(0, 0, 0, 4.5f, 1.8f, 6f)), w, "a car that drives past, stands before it or drives on a bridge above");
            var random = new Random(4840);
            int wrong = 0, touch = 0;
            for (int i = 0; i < 20000; i++)
            {
                Places.Body b = Of(20.0 * random.NextDouble() - 10.0, 20.0 * random.NextDouble() - 10.0, 360.0 * random.NextDouble(), 2f + 14f * (float)random.NextDouble(), 1.5f + (float)random.NextDouble());
                bool inside = false;   // a point of b in the bus
                for (int k = 0; k <= 16 && !inside; k++)
                    for (int s = -1; s <= 1 && !inside; s++)
                    {
                        float ahead = b.HalfM * (k / 8f - 1f), side = b.HalfWideM * s;
                        inside = Math.Abs(b.X + b.AheadX * ahead + b.AheadZ * side) <= bus.HalfWideM && Math.Abs(b.Z + b.AheadZ * ahead - b.AheadX * side) <= bus.HalfM;
                    }
                bool touches = Places.Touch(bus, b);
                wrong += inside && !touches || touches != Places.Touch(b, bus) ? 1 : 0;
                touch += touches ? 1 : 0;
            }
            s_Check(wrong == 0 && touch > 2000 && touch < 18000, w, $"{touch} of 20000 vehicles touch the bus, {wrong} wrong");
        }

        /// <summary>Other villages on powder days: a short, a middle and a long ride, few people and many.</summary>
        private static void PowderVillages()
        {
            const string w = "bus village";
            foreach (double ride in new[] { 0.7, 1.5, 2.5 })
                foreach (int people in new[] { 150, 300 })
                    for (int owned = 2; owned <= 4; owned++)
                    {
                        int[] brought = new int[2];
                        int most = 0, left = 0, stay = 0, together = 0, overlap = 0, noSeat = 0, own = 0, full = 0, late = 0, block = 0;
                        for (int powder = 0; powder < 2; powder++)
                            for (int city = 0; city < 12; city++)
                                Week(new Random(4300 + city), owned, 4, ref most, ref brought[powder], ref left, ref stay, ref together, ref overlap, ref noSeat, ref own, ref full, ref late, ref block, powder == 1, ride, people);
                        s_Check(stay == 0 && full == 0 && late == 0 && brought[1] * 100 >= brought[0] * 99, w, $"a ride of {ride} h, {people} people, {owned} buses: {brought[1] / 60.0:F1} people a day on powder days (else {brought[0] / 60.0:F1})");
                    }
        }

        private static void Week(Random random, int owned, int places, ref int most, ref int brought, ref int left, ref int stay, ref int together, ref int overlap, ref int noSeat, ref int own, ref int full, ref int late, ref int block, bool powder = false, double ride = 1.5, int villagers = 450, bool fromHill = true, double boughtAt = -1.0, double stuckAt = -1.0)
        {
            int all = owned;   // boughtAt: one bus until that hour of the second day
            bool there = boughtAt < 0.0;
            const int days = 5, seats = 80;
            const double close = 16.5;
            Rides.RideTimes times = Rides.FromRoad(ride * 182.0);
            var men = new List<Man>();
            for (int i = 0; i < villagers; i++)
                men.Add(new Man { Walk = Plan.WalkHours(500.0 * Math.Sqrt(random.NextDouble())), State = 7 });
            var cars = new List<Car>();
            var buses = new List<Fleet.Bus>();
            var order = new List<int>();
            bool ranUp = false;
            int ids = 0;
            double lastLoaded = -10.0, lastMade = -10.0;
            var said = new Dictionary<Man, BusAnswer>();
            int wasStop = -1, wasHill = -1;
            const int step = 3;
            for (int minute = 0; minute < days * 1440 + 720; minute += step)
            {
                double now = minute / 60.0, hour = now % 24.0;
                bool open = minute < days * 1440;
                owned = boughtAt >= 0.0 && now < 24.0 + boughtAt ? 1 : all;
                if (minute % 1440 == 0)
                {
                    ranUp = false;
                    foreach (BusAnswer a in said.Values)
                        noSeat += a == BusAnswer.NoSeat ? 1 : 0;
                    said.Clear();
                    foreach (Man m in men)
                        if (open && (m.State == 7 || m.State == 8 || m.State == 0))
                        {
                            m.State = 0;
                            m.Wakes = now + 4.2 + 4.8 * random.NextDouble();
                            m.Bed = 21.0 + 4.8 * random.NextDouble();
                        }
                }
                if (open && stuckAt >= 0.0 && Math.Abs(hour - stuckAt) < 1e-6)   // five guests are still at the hill and want to go home now
                    for (int i = 0; i < 5; i++)
                        if (men[i].State == 0)
                        {
                            men[i].State = 5;
                            men[i].At = now;
                        }
                Rides.Day day = Rides.DayOf(open, 9.0, close, times, cars.Count > 0, powder: powder && Fleet.HasEarlyRun(owned, places), ranUp: ranUp);
                // the rides
                foreach (Car c in cars)
                    if (!c.AtEnd && now >= c.Arrives)
                    {
                        c.AtEnd = true;
                        c.Since = now;
                        foreach (Man m in men)
                        {
                            if (m.In != c)
                                continue;
                            if (c.Down)
                            {
                                m.In = null;
                                m.State = 7;
                                c.Home--;
                            }
                            else
                            {
                                m.In = null;
                                c.Up--;
                                m.State = 4;
                                m.Until = now + Math.Max(Rides.LeastSki, Math.Min(2.0 + 5.0 * random.NextDouble(), close - hour));
                                brought++;
                            }
                        }
                    }
                int waiting = 0, coming = 0, skiing = 0, ready = 0, homeWaiting = 0;
                double longest = 0.0;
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
                    waiting += m.State == 2 ? 1 : 0;
                    coming += m.State == 1 ? 1 : 0;
                    skiing += m.State == 4 ? 1 : 0;
                    homeWaiting += m.State == 5 ? 1 : 0;
                    if (m.State == 5 || m.State == 6 && m.In.AtEnd && !m.In.Down)
                    {
                        ready++;
                        longest = Math.Max(longest, now - m.At);
                    }
                }
                int asking = 0;
                foreach (KeyValuePair<Man, BusAnswer> s in said)
                    asking += s.Value == BusAnswer.Early && s.Key.State == 0 ? 1 : 0;
                var people = new Rides.People { Waiting = waiting, Coming = coming, Asking = asking, Seats = seats, Fetch = homeWaiting, Up = ready + skiing };
                var home = new Rides.Home { Ready = ready, Waiting = homeWaiting, Skiing = skiing, Seats = seats, Longest = longest };
                Fill(cars, buses, order, now);
                int stop = Load(cars, buses, order, Plan.At.Stop, now, ref wasStop), hill = Load(cars, buses, order, Plan.At.Hill, now, ref wasHill);
                // the orders, one bus after the other
                for (int i = 0; i < cars.Count; i++)
                {
                    Car c = cars[i];
                    if (!c.AtEnd)
                        continue;
                    int taken = cars.FindAll(o => o != c && o.Down && o.HasPlace).Count;
                    if (c.Down && !c.HasPlace && taken < places)
                        c.HasPlace = true;
                    Fill(cars, buses, order, now);
                    for (int k = 0; k < cars.Count; k++)
                    {
                        Fleet.Bus b = buses[k];
                        b.Loads = k == stop || k == hill;
                        buses[k] = b;
                    }
                    Order o1 = Fleet.Decide(day, times, hour, ranUp, people, home, buses, i, taken < places, out bool parks);
                    if (parks)
                        c.Since = now;
                    if (o1 == Order.Remove)
                    {
                        if (c.Up + c.Home > 0)
                            stay += 1000;
                        cars.RemoveAt(i);
                        break;
                    }
                    if (o1 != Order.Go)
                        continue;
                    if (c.Down && c.Up > 0)
                    {
                        together += now - lastLoaded < Rides.MinStand - 1e-9 ? 1 : 0;
                        lastLoaded = now;
                    }
                    if (c.Down && c.Up == 0)
                    {
                        int seated = 0;   // seats of the other buses at the stop
                        foreach (Car other in cars)
                            seated += other != c && other.Down && other.AtEnd ? seats - other.Up : 0;
                        s_Emptied += waiting + coming > seated ? 1 : 0;
                        s_Stranded += Math.Max(0, waiting + coming - seated);
                    }
                    ranUp |= c.Down && day.Runs && hour >= day.Start && hour < day.LastBus;
                    c.Down = !c.Down;
                    c.AtEnd = false;
                    c.HasPlace = c.Down && taken < places;
                    c.Since = now;
                    c.LoadsSince = 0.0;
                    c.Arrives = now + (c.Down ? times.Down(hour) : times.Up(hour)) * (0.85 + 0.3 * random.NextDouble());
                }
                overlap += Math.Max(0, cars.FindAll(c => c.Down && c.HasPlace).Count - places);
                Fill(cars, buses, order, now);
                stop = Load(cars, buses, order, Plan.At.Stop, now, ref wasStop);
                hill = Load(cars, buses, order, Plan.At.Hill, now, ref wasHill);
                bool free = cars.FindAll(c => c.Down && c.HasPlace).Count < places;
                Fleet.Start start = cars.Count >= owned ? Fleet.Start.None : Fleet.StartNow(day, times, hour, ranUp, people, home, buses, fromHill ? owned - cars.Count : 0, free, free);
                if (start == Fleet.Start.Stop)
                    cars.Add(new Car { Id = ids++, Down = true, AtEnd = true, HasPlace = true, Since = now, Arrives = now });
                if (start == Fleet.Start.Hill)
                {
                    if (ready + skiing + waiting + coming + asking == 0)
                    {
                        block += now - lastMade < Fleet.Gap - 1e-9 ? 1 : 0;
                        lastMade = now;
                    }
                    cars.Add(new Car { Id = ids++, Down = true, HasPlace = free, Since = now, Arrives = now + times.Down(hour) });
                }
                if (open && day.Runs && Math.Abs(hour - Math.Floor(day.EarlyLeave * 20.0) / 20.0) < 1e-6)
                    late += Math.Max(0, Math.Min(owned, places) - cars.FindAll(c => c.Down && c.AtEnd).Count);
                most = Math.Max(most, cars.Count);
                if (!there && now >= 24.0 + boughtAt)
                {
                    there = cars.Count >= owned;
                    s_Waited = Math.Max(s_Waited, now - 24.0 - boughtAt);
                }
                // who gets on
                Car up = stop >= 0 ? cars[stop] : null, down = hill >= 0 ? cars[hill] : null;
                bool calls = Fleet.CallsAll(day, times, hour, home, buses, hill);
                foreach (Man m in men)
                {
                    if (m.State == 2 && up != null && up.Up < seats)
                    {
                        m.State = 3;
                        m.In = up;
                        up.Up++;
                    }
                    else if (m.State == 5 && down != null && down.Home < seats)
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
                Fill(cars, buses, order, now);
                int aboard = 0;
                foreach (Car c in cars)
                    aboard += c.Up;
                int room = Rides.EveningSeats(times, seats) * owned - waiting - coming - aboard - ready - skiing;
                people.Waiting = people.Coming = 0;
                foreach (Man m in men)
                {
                    people.Waiting += m.State == 2 ? 1 : 0;
                    people.Coming += m.State == 1 ? 1 : 0;
                }
                Fleet.Lead lead = Fleet.LeadOf(people, buses, owned, stop, room, Rides.Worth(day, times, hour) && free);
                double since = lead.Bus < 0 ? hour : hour - (lead.Where == Plan.At.Stop ? buses[lead.Bus].Stood : now - cars[lead.Bus].Since);
                double rest = lead.Bus >= 0 ? buses[lead.Bus].Rest : 0.0;
                Plan.Offer offer = lead.Where == Plan.At.Stop && Fleet.IsEarly(day, ranUp, buses, lead.Bus) ? Plan.OfferOf(Rides.Early(day), times, hour, lead.Where, since, rest, rest, lead.Seats) : default;
                if (!offer.Runs)
                    offer = Plan.OfferOf(day, times, hour, lead.Where, since, rest, rest, lead.Seats);
                offer.MoreSeats = lead.MoreSeats;
                foreach (Man m in men)
                {
                    if (m.State == 0 && now >= m.Wakes && minute % 15 == 0)
                    {
                        BusAnswer a = Plan.Judge(offer, hour, m.Walk, m.Bed, close);
                        if (a == BusAnswer.Planned)
                        {
                            m.State = 1;
                            m.At = now + m.Walk;
                            offer.Seats--;
                        }
                        if (!said.TryGetValue(m, out BusAnswer before) || Plan.Replaces(a, before))
                            said[m] = a;
                    }
                    else if (m.State == 2 && !offer.Runs && now - m.At > 0.2 && up == null && !buses.Exists(b => b.Where == Plan.At.Down))
                    {
                        m.State = 8;
                        left++;
                    }
                }
            }
            foreach (Man m in men)
                stay += m.State >= 1 && m.State <= 6 ? 1 : 0;
        }

        private static void Fill(List<Car> cars, List<Fleet.Bus> buses, List<int> order, double now)
        {
            var loads = new HashSet<int>();
            for (int i = 0; i < buses.Count && buses.Count == cars.Count; i++)
                if (buses[i].Loads)
                    loads.Add(i);
            buses.Clear();
            order.Clear();
            for (int i = 0; i < cars.Count; i++)
            {
                Car c = cars[i];
                buses.Add(new Fleet.Bus
                {
                    Where = c.AtEnd ? c.Down ? Plan.At.Stop : Plan.At.Hill : c.Down ? Plan.At.Down : Plan.At.Up, Able = true, HasPlace = c.HasPlace || !c.Down, CanStand = true, Up = c.Up, Home = c.Home,
                    Stood = now - Math.Max(c.Since, c.LoadsSince), Rest = c.AtEnd ? 0.0 : Math.Max(0.0, c.Arrives - now), Loads = c.AtEnd && loads.Contains(i),
                });
                order.Add(c.Id);
            }
        }

        private static int Load(List<Car> cars, List<Fleet.Bus> buses, List<int> order, Plan.At end, double now, ref int was)
        {
            int i = Fleet.Loader(buses, order, end), id = i < 0 ? -1 : cars[i].Id;
            if (i >= 0 && was >= 0 && was != id)
                cars[i].LoadsSince = now;
            if (i >= 0)
            {
                Fleet.Bus b = buses[i];
                b.Loads = true;
                b.Stood = now - Math.Max(cars[i].Since, cars[i].LoadsSince);
                buses[i] = b;
            }
            was = id;
            return i;
        }
    }
}
