// Tests for who takes the Ski Bus (SkiBusPlanRules): the next run, one person's morning, the wish to go, and a whole village.
// Oracles are literal hand values, floats +-0.01.

using System;
using SkiResortMod.Systems;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using Plan = SkiResortMod.Systems.SkiBusPlanRules;
using static ResortBatch.Tolerance;

namespace ResortBatch
{
    public static class SkiBusPlanTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Offers();
            Paces();
            Seats();
            Mornings();
            WaysHome();
            Wishes();
            Village();
        }

        private static readonly Rides.RideTimes s_Times = new Rides.RideTimes { UpMorning = 1.5, UpLater = 3.0, DownMorning = 1.5, DownLater = 3.0, Home = 6.0, Night = 3.0 };

        private static void Offers()
        {
            const string w = "bus offers";
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, s_Times);
            Plan.Offer o = Offer(d, s_Times, 4.0, Plan.At.None, 4.0);
            s_Check(o.Runs && !o.Sure && Near(o.Ready, 7.0, 0.01) && Near(o.Latest, 8.5, 0.01) && Near(o.Up, 1.5, 0.01) && o.Seats == 80, w, "before the coach is made: from the stop between 07:00 and 08:30");
            s_Check(Near(Offer(d, s_Times, 7.5, Plan.At.Stop, 6.5).Ready, 7.0, 0.01) && Near(Offer(d, s_Times, 5.0, Plan.At.Stop, -1.0).Ready, 7.0, 0.01) && Offer(d, s_Times, 5.0, Plan.At.Stop, -1.0).Sure, w,
                    "at the stop since 06:30 or since last night: still 07:00");
            s_Check(Near(Offer(d, s_Times, 6.0, Plan.At.Down, 6.0, 1.5).Ready, 7.75, 0.01) && Near(Offer(d, s_Times, 9.0, Plan.At.Down, 6.0, 0.5).Ready, 9.75, 0.01) && Offer(d, s_Times, 9.0, Plan.At.Down, 6.0, 0.5).Sure, w,
                    "on the way down at 06:00 with the whole ride ahead: 07:45. At 09:00 with half an hour ahead: 09:45");
            s_Check(!Offer(d, s_Times, 9.5, Plan.At.Hill, 9.5).Runs && Near(Offer(d, s_Times, 8.5, Plan.At.Hill, 8.5).Ready, 10.5, 0.01), w,
                    "back at the hill at 09:30: a second run would come at 14:30, too late. At 08:30 it still leaves the stop at 10:30");
            var near = new Rides.RideTimes { UpMorning = 0.3, UpLater = 0.6, DownMorning = 0.3, DownLater = 0.6, Home = 1.2, Night = 0.6 };
            Rides.Day n = Rides.DayOf(true, 9.0, 16.5, near);
            s_Check(Near(Offer(n, near, 9.0, Plan.At.Hill, 8.5).Ready, 9.8, 0.01) && Near(Offer(n, near, 9.0, Plan.At.Up, 8.8).Ready, 9.9, 0.01), w, "close by: the next run at 09:48, or 09:54 from the road");
            s_Check(!Offer(Rides.DayOf(false, 9.0, 16.5, s_Times), s_Times, 6.0, Plan.At.Stop, 5.0).Runs, w, "a closed area offers nothing");
            s_Check(Near(o.Home, 3.0, 0.01) && Near(Offer(d, Rides.Learn(s_Times, false, 16.0, 6.5), 4.0, Plan.At.None, 4.0).Home, 3.5, 0.01) && Near(Offer(d, Rides.Learn(s_Times, false, 16.0, 2.0), 4.0, Plan.At.None, 4.0).Home, 2.0, 0.01), w,
                    "the way home: twice the ride up, then half an hour more, or the real one when it is shorter");
        }

        private static Plan.Offer Offer(in Rides.Day d, in Rides.RideTimes t, double hour, Plan.At at, double since, double rest = 0.0, double pace = 0.0) =>
            Plan.OfferOf(d, t, hour, at, since, rest, pace, 80);

        /// <summary>Only a coach that will be there in time takes people out of their homes. The numbers of the last case are from a game: 82 people
        /// set out between 08:00 and 09:30 for a coach that did 300 m in 3 hours.</summary>
        private static void Paces()
        {
            const string w = "bus pace";
            s_Check(Near(Plan.RestHours(5000.0, 10000.0, 3.0), 1.5, 0.01) && Near(Plan.RestHours(0.0, 10000.0, 3.0), 0.0, 0.01) && Near(Plan.RestHours(double.NaN, 10000.0, 3.0), 3.0, 0.01) &&
                    Near(Plan.RestHours(5000.0, 0.0, 3.0), 3.0, 0.01) && Near(Plan.RestHours(90000.0, 10000.0, 3.0), 6.0, 0.01), w, "half the road: half the ride. Not known: the whole ride");
            s_Check(Plan.PaceHours(900.0, 0.0, 0.4) == 0.0 && Near(Plan.PaceHours(900.0, 300.0, 1.0), 3.0, 0.01) && Plan.PaceHours(900.0, 0.0, 1.0) > 1000.0 && Plan.PaceHours(0.0, 0.0, 1.0) == 0.0, w,
                    "300 m in an hour: 3 hours for 900 m. A stand of under half an hour says nothing, an hour says it does not come");
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, s_Times);
            Plan.Offer far = Offer(d, s_Times, 5.0, Plan.At.None, 5.0), wreck = Offer(d, s_Times, 7.0, Plan.At.Down, 5.0, 0.5, double.PositiveInfinity);
            s_Check(Plan.Judge(far, 6.4, 0.5, 23.0, 16.5) == BusAnswer.Early && wreck.Runs && !wreck.Sure && Near(wreck.Ready, 7.75, 0.01) && Plan.Judge(wreck, 7.3, 0.5, 23.0, 16.5) == BusAnswer.Early, w,
                    "the coach is still at the hill, or cannot drive now: nobody sets out, but the run is still to come");
            Plan.Offer slow = Offer(d, s_Times, 7.0, Plan.At.Down, 5.0, 0.5, 2.0);
            s_Check(slow.Sure && Near(slow.Ready, 9.25, 0.01) && Plan.Judge(slow, 7.0, 0.5, 23.0, 16.5) == BusAnswer.Early && Plan.Judge(slow, 8.3, 0.5, 23.0, 16.5) == BusAnswer.Planned, w,
                    "slow, but in time: people set out for the hour it will really be there");
            Rides.RideTimes game = Rides.FromRoad(509.0);
            Rides.Day open = Rides.DayOf(true, 9.0, 22.0, game);
            int sent = 0;
            for (double hour = 7.0; hour < 10.0; hour += 0.1)
            {
                double rest = 1300.0 - 100.0 * (hour - 7.0);
                Plan.Offer jam = Offer(open, game, hour, Plan.At.Down, 0.8, Plan.RestHours(rest, 10145.0, game.DownMorning), Plan.PaceHours(rest, 75.0, 0.75));
                sent += Plan.Judge(jam, hour, 0.5, 26.0, 22.0) == BusAnswer.Planned ? 1 : 0;
            }
            s_Check(sent == 0, w, $"the jam in front of the village: {sent} of 30 looks send somebody out");
        }

        /// <summary>The seats are counted by one system and given away by another, one look later. A look comes twice before the count does.</summary>
        private static void Seats()
        {
            const string w = "bus seats";
            var fresh = new NewBusGuests<int>();
            int revision = 0, counted = 0, planned = 0, other = 0, offered = 80, lookers = 60, plans = 0;
            for (int look = 0; look < 12; look++)
            {
                for (int i = 0; i < plans; i++)
                    fresh.Add(1, revision + 1);   // the plans of the last look are handed over
                planned += plans;
                revision++;
                plans = Math.Min(lookers, Math.Max(0, offered - fresh.At(1)));   // the next look, before the seats are counted again
                other = Math.Max(other, fresh.At(2));
                counted = revision - look % 2;   // the count knows this list, or only the one before
                fresh.Counted(counted);
                offered = 80 - (planned - fresh.At(1));
            }
            s_Check(planned == 80 && other == 0, w, $"{planned} people are planned for 80 seats");
            Plan.Offer o = Offer(Rides.DayOf(true, 9.0, 16.5, s_Times), s_Times, 5.0, Plan.At.Stop, 4.5), full = o;
            full.Seats = 0;
            s_Check(Plan.AsksHome(o, false) && !Plan.AsksHome(o, true) && !Plan.AsksHome(full, false) && !Plan.AsksHome(default, false), w, "a home next to a lodge, or a full bus: its pass holders plan without the bus");
            int free = 0;
            for (int a = 0; a < (int)BusAnswer.Count; a++)
                free += Plan.CannotRide((BusAnswer)a) ? 1 : 0;
            s_Check(free == 3 && Plan.CannotRide(BusAnswer.NoSeat) && Plan.CannotRide(BusAnswer.NoTimeUp) && Plan.CannotRide(BusAnswer.NoTimeHome), w, "no seat, too late for it, or home too late with it: a holder may drive");
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, s_Times);
            Plan.Offer left = Offer(d, s_Times, 6.0, Plan.At.Down, 6.0, Plan.RestHours(double.NaN, 10000.0, 1.5), Plan.PaceHours(double.NaN, 0.0, 1.0));
            s_Check(left.Sure && Near(left.Ready, 7.75, 0.01), w, "a coach that has just left the hill, its road not known yet: the whole ride is ahead of it");
        }

        private static void Mornings()
        {
            const string w = "bus mornings";
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, s_Times);
            Plan.Offer o = Offer(d, s_Times, 5.0, Plan.At.Stop, 4.5);
            s_Check(Near(Plan.WalkHours(500.0), 2.06, 0.01), w, "500 m are 2 hours on the clock");
            s_Check(Plan.Judge(o, 5.0, 2.0, 23.0, 16.5) == BusAnswer.Planned && Plan.Judge(o, 4.4, 2.0, 23.0, 16.5) == BusAnswer.Early && Plan.Judge(o, 6.51, 2.0, 23.0, 16.5) == BusAnswer.NoTimeUp &&
                    Plan.Judge(o, 6.49, 2.0, 23.0, 16.5) == BusAnswer.Planned, w, "2 h of walking: sets out between 04:30 and 06:30");
            s_Check(Plan.Judge(o, 6.5, 0.1, 23.0, 16.5) == BusAnswer.Planned && Plan.Judge(o, 6.3, 0.1, 23.0, 16.5) == BusAnswer.Early && Plan.Judge(o, 8.3, 0.1, 23.0, 16.5) == BusAnswer.Planned, w,
                    "next door: from 06:24 on");
            s_Check(Plan.Judge(o, 5.0, 2.0, 18.9, 16.5) == BusAnswer.NoTimeHome && Plan.Judge(o, 5.0, 2.0, 19.1, 16.5) == BusAnswer.Planned, w, "home by 19:00 at the earliest: off the hill at 14:00, 3 h of road, 2 h of walking");
            Rides.RideTimes slow = s_Times;
            for (int evening = 0; evening < 8; evening++)
                slow = Plan.EndEvening(Rides.Learn(slow, false, 16.0, 6.5));
            Plan.Offer learned = Offer(d, slow, 5.0, Plan.At.Stop, 4.5);
            s_Check(Plan.Judge(learned, 5.0, 2.0, 22.4, 16.5) == BusAnswer.NoTimeHome && Plan.Judge(learned, 5.0, 2.0, 22.6, 16.5) == BusAnswer.Planned, w, "with a learned ride home of 6.5 h: bed after 22:30");
            s_Check(Near(Plan.SkiUntil(o, 1.0, 24.0), 20.0, 0.01), w, "bed at midnight, no night skiing: the day ends with the afternoon's ride");
            Rides.Day late = Rides.DayOf(true, 9.0, 22.0, s_Times);
            Plan.Offer night = Offer(late, s_Times, 5.0, Plan.At.Stop, 4.5);
            s_Check(Near(Plan.SkiUntil(night, 1.0, 25.5), 21.5, 0.01) && Near(Plan.SkiUntil(night, 1.0, 22.0), 18.0, 0.01), w,
                    "night skiing until 22:00: with bed at 01:30 the day ends at 21:30, with bed at 22:00 it ends at 18:00");
            Plan.Offer full = o;
            full.Seats = 0;
            s_Check(Plan.Judge(full, 5.0, 2.0, 23.0, 16.5) == BusAnswer.NoSeat && Plan.Judge(o, 5.0, 2.0, 23.0, 10.0) == BusAnswer.NoTimeUp, w, "no seat, or the lifts close too early");
        }

        /// <summary>A ride up of 2.8 h, and one evening with a jam.</summary>
        private static void WaysHome()
        {
            const string w = "bus way home";
            Rides.RideTimes t = Rides.FromRoad(2.8 * 182.0);
            double Home(Rides.RideTimes of) => Plan.HomeOf(of, of.HomePlan);
            Rides.RideTimes Evening(Rides.RideTimes of, params double[] rides)
            {
                foreach (double hours in rides)
                    of = Rides.Learn(of, false, 16.0, hours);
                return Plan.EndEvening(of);
            }
            Rides.RideTimes one = Evening(t, 10.9, 12.8, 10.3), three = Evening(Evening(one, 11.0), 11.0), five = Evening(Evening(three, 11.0), 11.0);
            Rides.RideTimes live = Rides.Learn(Rides.Learn(t, false, 16.0, 10.9), false, 15.0, 12.8);
            s_Check(Near(Home(t), 5.6, 0.01) && Near(Home(live), 6.1, 0.01) && Near(Home(one), 6.1, 0.01) && one.Home > 10.0, w, $"one evening with three late buses is one lesson, half an hour more: {Home(one):F2}");
            s_Check(Near(Home(three), 7.1, 0.01) && Near(Home(five), Plan.MostHome, 0.01) && Near(Home(Evening(five, 11.0)), Plan.MostHome, 0.01), w, "a jam each evening keeps more people away each day, up to 8 h");
            Rides.RideTimes still = five;
            int days = 0;
            for (; Home(still) >= 6.0 && days < 20; days++)
                still = Plan.EndEvening(still);
            s_Check(days >= 2 && days <= 4, w, $"without one ride home the plan is near the guess again after {days} days");
            s_Check(Near(Home(Evening(three, 5.0)), 6.05, 0.01) && Near(Home(Evening(t, 3.0)), 3.0, 0.01), w, "a good evening counts by half, and the first one replaces the guess");
            s_Check(Plan.SlowHome(t, 1.0) == -1 && Plan.SlowHome(one, 1.0) == -1 && Plan.SlowHome(three, 1.0) == 11 && Plan.SlowHome(three, 0.5) == -1 && Plan.SlowHome(Evening(three, 5.0), 1.0) == -1 && Plan.SlowHome(default, 1.0) == -1, w,
                    $"the hub says it after the third bad evening ({Plan.SlowHome(three, 1.0)}), and no more after a good one");
            Rides.RideTimes far = Rides.FromRoad(4.0 * 182.0), taught = Rides.Learn(far, false, 16.0, 9.0);
            s_Check(Home(far) >= Plan.FewComeFrom && Plan.SlowHome(far, 1.0) == -1 && Plan.SlowHome(Rides.Learn(far, true, 7.0, 4.0), 1.0) == -1 && Plan.SlowHome(taught, 1.0) == 9, w, "a ride up of 4 h: the guess for the way home is no fact on the first day");
            Rides.RideTimes grown = SkiBusRouteRules.Scaled(three, 1.2);
            s_Check(Near(Home(SkiBusRouteRules.Scaled(three, 0.5)), 3.55, 0.01) && Near(grown.HomePlan.Hours, 8.52, 0.01) && Near(Home(SkiBusRouteRules.Scaled(t, 0.5)), 2.8, 0.01), w, "a stop on the route has its part of it");

            // how many people of a village have a day that is long enough: with the walk to the stop, and 200 m from the drop-off to the lodge
            int Come(Rides.RideTimes of)
            {
                var random = new Random(484);
                Rides.Day d = Rides.DayOf(true, 9.0, 22.0, of, true);
                double come = 0.0;
                for (int i = 0; i < 20000; i++)
                {
                    double late = 4.8 * random.NextDouble(), walk = Plan.WalkHours(500.0 * Math.Sqrt(random.NextDouble()));
                    Plan.Offer o = Offer(d, of, 5.0, Plan.At.Stop, 4.0);
                    o.Walk = Plan.WalkHours(200.0);
                    double hour = Math.Max(4.2 + late, o.Ready - 0.5 - walk), bed = 21.0 + late;
                    if (Plan.Judge(o, hour, walk, bed, 22.0) == BusAnswer.Planned)
                        come += Plan.TripWorth(Plan.SkiUntil(o, walk, bed) - Plan.Arrives(o, hour, walk), 2.0 * (walk + o.Walk) + o.Up + o.Home);
                }
                return (int)come;
            }
            int first = Come(t), next = Come(one), last = Come(five);
            s_Check(next * 5 > first * 3 && last * 5 < next, w, $"of 20,000 people {first} come on the first day, {next} after one evening with a jam, {last} after five");
        }

        private static void Wishes()
        {
            const string w = "bus wishes";
            s_Check(Plan.TripWorth(1.9, 1.0) == 0.0 && Near(Plan.TripWorth(6.0, 3.0), 1.0, 0.01) && Near(Plan.TripWorth(4.0, 8.0), 0.667, 0.01), w, "worth the way: 0 under 2 h, 1 for 6 h of skiing and 3 h of road, 0.67 for 4 and 8");
            s_Check(Near(Plan.DayChance(0.2, 0.0, 1.0), 0.36, 0.01) && Near(Plan.DayChance(0.2, 0.5, 1.0), 0.5, 0.01) && Near(Plan.DayChance(0.2, 0.0, 0.5), 0.18, 0.01) && Plan.DayChance(0.0, 0.0, 1.0) == 0.0, w,
                    "a chance of 20 % a decision is 36 % a day, a pass holder's share counts when it is higher");
            int under = 0;
            for (int i = 0; i < 20000; i++)
                under += Plan.DayRoll((ulong)i * 65537UL, 20 + i % 7) < 0.36 ? 1 : 0;
            s_Check(under > 6900 && under < 7500 && Plan.DayRoll(5UL, 1) == Plan.DayRoll(5UL, 1) && Plan.DayRoll(5UL, 1) != Plan.DayRoll(5UL, 2), w, $"{under} of 20,000 households go at 36 %, the same ones after a load");
        }

        /// <summary>A village of 900 people, 7 km away, with the game's sleep hours and a stop in the middle, over 60 mornings.</summary>
        private static void Village()
        {
            const string w = "bus village";
            var random = new Random(422);
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, s_Times);
            int days = 60, planned = 0, onTime = 0, wrong = 0, ski2 = 0;
            for (int day = 0; day < days; day++)
            {
                for (int home = 0; home < 360; home++)
                {
                    double walk = Plan.WalkHours(500.0 * Math.Sqrt(random.NextDouble())), roll = Plan.DayRoll((ulong)(home * 7919 + 13), day);
                    if (roll >= Plan.DayChance(0.2, 0.0, Plan.TripWorth(6.5, 1.5 + 3.0 + 2 * walk)))
                        continue;
                    for (int person = 0; person < 2 + home % 2; person++)
                    {
                        double wakes = 4.2 + 4.8 * random.NextDouble(), bed = 21.0 + 4.8 * random.NextDouble();
                        if (random.NextDouble() < 0.5)
                            continue;   // work or school
                        for (double hour = wakes; hour < 11.0; hour += 0.234)
                        {
                            Plan.Offer o = Offer(d, s_Times, hour, hour < d.Start ? Plan.At.None : hour < 6.5 ? Plan.At.Down : Plan.At.Stop, hour < 6.5 ? d.Start : 6.5, 6.5 - hour);
                            BusAnswer a = Plan.Judge(o, hour, walk, bed, 16.5);
                            if (a == BusAnswer.Early)
                                continue;
                            if (a != BusAnswer.Planned)
                                break;
                            planned++;
                            onTime += hour + walk <= o.Latest + 1e-9 ? 1 : 0;
                            double there = Plan.Arrives(o, hour, walk), until = Plan.SkiUntil(o, walk, bed);
                            ski2 += Math.Min(16.5, until) - there >= 2.0 - 1e-9 ? 1 : 0;
                            wrong += until + 3.0 + walk > bed + 1e-9 ? 1 : 0;
                            break;
                        }
                    }
                }
            }
            s_Check(planned / days >= 50 && onTime == planned && ski2 == planned && wrong == 0, w, $"{planned / days} of 900 villagers a day, all in time for the coach, with 2 h of skiing and home by bedtime");
        }
    }
}
