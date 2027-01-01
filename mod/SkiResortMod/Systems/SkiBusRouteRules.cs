// A route: up to three more Ski Bus Stops ride along with the buses of one stop, the home. On the way up a bus calls at them from the home
// to the hill, on the way home the other way around. The home's fleet and timetable stay SkiBusFleetRules and SkiBusRideRules: a call is a part
// of the ride. All seats are one pool, so a person who is told to come has one, at each stop. While people ask at the other
// stops, each stop keeps its equal part (SeatsAt): those near the hill are asked last.
// - Resolve: whose buses serve which stop. BestOrder, Way: the order of the calls and the hours between them. Pick: which route a new stop joins.
// - Combine, Uncovered, SeatsHere: what the home's buses see. NextUp, NextDown, LeavesCall: where a bus calls. OfferAt: what a stop's people are told.
// Without other stops each answer is the one of a stop with its own buses (tests/ResortBatch "bus answers").
// Pure file: System only. Engine notes: EngineNotes/SkiCoachSystem.md

using System;
using System.Collections.Generic;
using Home = SkiResortMod.Systems.SkiBusRideRules.Home;
using Offer = SkiResortMod.Systems.SkiBusPlanRules.Offer;
using People = SkiResortMod.Systems.SkiBusRideRules.People;
using RideTimes = SkiResortMod.Systems.SkiBusRideRules.RideTimes;

namespace SkiResortMod.Systems
{
    public static class SkiBusRouteRules
    {
        /// <summary>The stops of a route with its home.</summary>
        public const int MostStops = 4;

        /// <summary>A new stop joins a route that grows by this many hours at most.</summary>
        public const double MostGrowth = 0.5;

        /// <summary>What a call costs the ride up: to the curb, the people who get on, back into the traffic. Measured in the game: 0.18 to 0.33 h.</summary>
        public const double CallHours = 0.25;

        /// <summary>What a call costs the ride home, where people only get off. Measured in the game: up to 0.06 h, on average 0.03 h.</summary>
        public const double CallHomeHours = 2.0 / 60.0;

        /// <summary>Hours of the way, or a part of it, in each direction: only the calls make them differ.</summary>
        public struct Both
        {
            public double Up, Home;

            public Both(double up, double home)
            {
                Up = up;
                Home = home;
            }
        }

        /// <summary>A bus on the way up waits this long for people who are on the way to the stop, and at most twice that for those who are getting on.</summary>
        public const double CallStand = 0.25;

        /// <summary>On a route with more stops the bus waits at the home at most this long for people on the way: others wait for it further on.</summary>
        public const double HomeHold = 0.5;

        /// <summary>The home's day as its route drives it. With more stops no run waits for cars (LaterHold): people at the next stops are told the hour at which the bus can be there first.</summary>
        public static SkiBusRideRules.Day DayOf(SkiBusRideRules.Day home, int stops)
        {
            if (stops <= 1)
                return home;
            home.Hold = HomeHold;
            home.LaterHold = 0.0;
            return home;
        }

        /// <summary>One stop as it is saved. Home: the index of the stop whose buses it wants, -1 = its own.</summary>
        public struct Link
        {
            public int Home;
            public int Area;   // of its ski area
        }

        /// <summary>Whose buses serve each stop, its own index for its own. A home of another ski area, one that wants to ride along itself, or one with
        /// enough stops already does not count.</summary>
        public static void Resolve(IReadOnlyList<Link> stops, List<int> homes)
        {
            homes.Clear();
            for (int i = 0; i < stops.Count; i++)
            {
                int h = stops[i].Home, others = 0;
                bool rides = h >= 0 && h < stops.Count && h != i && stops[h].Home < 0 && stops[h].Area == stops[i].Area;
                for (int k = 0; k < i && rides; k++)
                    others += homes[k] == h && k != h ? 1 : 0;
                homes.Add(rides && others < MostStops - 1 ? h : i);
            }
        }

        /// <summary>The stops from the home (first) to the one nearest the hill in the order with the shortest ride. <paramref name="legs"/>: the hours from
        /// stop to stop, the home is 0 and the hill the last index, infinite = no road. The hours of the ride without the calls, infinite when no order has a
        /// road.</summary>
        public static double BestOrder(double[,] legs, List<int> order)
        {
            int hill = legs.GetLength(0) - 1;
            var now = new List<int>(hill) { 0 };
            var best = new List<int>(hill);
            double least = double.PositiveInfinity;
            void Next(double hours)
            {
                int last = now[now.Count - 1];
                if (now.Count == hill)
                {
                    if (hours + legs[last, hill] < least)
                    {
                        least = hours + legs[last, hill];
                        best.Clear();
                        best.AddRange(now);
                    }
                    return;
                }
                for (int i = 1; i < hill; i++)
                {
                    if (now.Contains(i))
                        continue;
                    now.Add(i);
                    Next(hours + legs[last, i]);
                    now.RemoveAt(now.Count - 1);
                }
            }
            Next(0.0);
            order.Clear();
            order.AddRange(best);
            return least;
        }

        /// <summary>The hours between each call and the hill with the calls on the way, by its place in <paramref name="order"/>. The first is the whole ride.</summary>
        public static void Way(double[,] legs, IReadOnlyList<int> order, List<Both> rest)
        {
            rest.Clear();
            var hours = new Both();
            for (int i = order.Count - 1; i >= 0; i--)
            {
                bool last = i == order.Count - 1;
                double leg = legs[order[i], last ? legs.GetLength(0) - 1 : order[i + 1]];
                hours = new Both(hours.Up + leg + (last ? 0.0 : CallHours), hours.Home + leg + (last ? 0.0 : CallHomeHours));
                rest.Insert(0, hours);
            }
        }

        /// <summary>The part of the whole ride that lies between this call and the hill. 1 for the home, whatever the hours are.</summary>
        public static Both Share(IReadOnlyList<Both> rest, int call) =>
            call <= 0 || !(rest[0].Up > 0.0) || !(rest[0].Home > 0.0) ? new Both(1.0, 1.0) : new Both(Math.Min(1.0, rest[call].Up / rest[0].Up), Math.Min(1.0, rest[call].Home / rest[0].Home));

        /// <summary>The ride times of a part of the ride, or of a ride that has grown: the same day, another way.</summary>
        public static RideTimes Scaled(RideTimes times, double factor) => Scaled(times, new Both(factor, factor));

        public static RideTimes Scaled(RideTimes times, Both factor)
        {
            if (!times.Known)
                return times;
            double Next(double hours, double by) => by == 1.0 || !(by > 0.0) || double.IsInfinity(by) ? hours : Math.Max(SkiBusRideRules.MinRide, Math.Min(SkiBusRideRules.MaxRide, hours * by));
            times.UpMorning = Next(times.UpMorning, factor.Up);
            times.UpLater = Next(times.UpLater, factor.Up);
            times.DownMorning = Next(times.DownMorning, factor.Home);
            times.DownLater = Next(times.DownLater, factor.Home);
            times.Home = Next(times.Home, factor.Home);
            times.Night = Next(times.Night, factor.Home);
            times.HomePlan = Plan(times.HomePlan);
            times.NightPlan = Plan(times.NightPlan);
            return times;

            SkiBusPlanRules.WayHome Plan(SkiBusPlanRules.WayHome way)
            {
                way.Hours = way.Hours > 0.0 ? Next(way.Hours, factor.Home) : 0.0;
                way.Sum = way.Rides > 0 ? way.Rides * Next(way.Sum / way.Rides, factor.Home) : 0.0;
                return way;
            }
        }

        public enum Joining : byte { Joins = 0, Full = 1, Detour = 2, NoDay = 3 }

        /// <summary>May a stop join this route by itself? <paramref name="stops"/>: those it has now. <paramref name="was"/>, <paramref name="grown"/>: the hours
        /// of the whole ride without it and with it (Way). <paramref name="opens"/>, <paramref name="closes"/>: a day of the season. NoDay: the longer ride
        /// would leave no time to ski.</summary>
        public static Joining MayJoin(int stops, double was, double grown, in RideTimes times, double opens, double closes)
        {
            return stops < MostStops && !(grown - was <= MostGrowth) ? Joining.Detour : MayChoose(stops, was, grown, times, opens, closes);
        }

        /// <summary>May the player let a stop join this route? A longer detour is his choice. A route that is full, and a ride that leaves no time to ski, are
        /// not.</summary>
        public static Joining MayChoose(int stops, double was, double grown, in RideTimes times, double opens, double closes)
        {
            if (stops >= MostStops)
                return Joining.Full;
            bool way = grown > 0.0 && !double.IsInfinity(grown);
            return way && SkiBusRideRules.DayOf(true, opens, closes, Scaled(times, was > 0.0 ? grown / was : 1.0), true).Runs ? Joining.Joins : Joining.NoDay;
        }

        /// <summary>The route that a new stop joins: the one that grows least. <paramref name="growth"/>: the hours by route, NaN or above MostGrowth = it cannot
        /// join that one. -1: it gets its own bus.</summary>
        public static int Pick(IReadOnlyList<double> growth)
        {
            int best = -1;
            for (int i = 0; i < growth.Count; i++)
                if (growth[i] <= MostGrowth && (best < 0 || growth[i] < growth[best]))
                    best = i;
            return best;
        }

        // ---------------------------------------------------------------- what the home's buses see

        /// <summary>A bus on the way up. Next: the first call that is still ahead of it, or where it stands now.</summary>
        public struct OnRoad
        {
            public int Next, Free;
            public double ToNext;   // hours, 0 when it stands there
            public double Leaves;   // hours until it has left Next
            public double Ride;     // hours of its whole ride up
        }

        /// <summary>The hours until this bus has left a call that is still ahead of it (People.Part).</summary>
        private static double LeavesIn(IReadOnlyList<People> byCall, in OnRoad bus, int call)
        {
            int next = Math.Max(bus.Next, 1);
            return next == call ? bus.Leaves : bus.ToNext + Math.Max(0.0, byCall[next].Part - byCall[call].Part) * bus.Ride + CallStand;
        }

        /// <summary>The people of a stop who can sit in a bus on the way up: those who are there before it leaves. Who comes after the first bus can only have a
        /// seat in a later one.</summary>
        private static int CanCatch(IReadOnlyList<People> byCall, IReadOnlyList<OnRoad> up, int call)
        {
            People here = byCall[call];
            int most = here.Waiting + here.Coming;
            for (int k = 0; k < up.Count && here.Comes != null; k++)
            {
                if (up[k].Next > call || up[k].Free <= 0)
                    continue;
                double leaves = LeavesIn(byCall, up[k], call);
                int later = 0;
                for (int j = 0; j < up.Count; j++)
                    later += up[j].Next <= call && up[j].Free > 0 && LeavesIn(byCall, up[j], call) > leaves ? up[j].Free : 0;
                most = Math.Min(most, here.Waiting + here.ComesWithin(leaves) + later);
            }
            return most;
        }

        /// <summary>The people at the other stops, by call (0 = the home, not read), for whom no bus on the way up has a seat that they can reach. They need a bus
        /// that is still at the home. Who misses a bus on the road must not turn up here only when it has left: his seat would be sold by then.</summary>
        public static int Uncovered(IReadOnlyList<People> byCall, IReadOnlyList<OnRoad> up)
        {
            int left = 0, free = 0;
            for (int i = 1; i < byCall.Count; i++)
            {
                for (int k = 0; k < up.Count; k++)
                    free += Math.Max(up[k].Next, 1) == i ? Math.Max(0, up[k].Free) : 0;
                int people = byCall[i].Waiting + byCall[i].Coming, taken = Math.Min(free, CanCatch(byCall, up, i));
                free -= taken;
                left += people - taken;
            }
            return left;
        }

        /// <summary>The people at the other stops who want a later run, less those whom a bus on the way up can take: they set out when it comes near.</summary>
        private static int StillAsking(IReadOnlyList<People> byCall, IReadOnlyList<OnRoad> up)
        {
            int seats = Uncovered(byCall, up), first = byCall.Count, left = 0;
            for (int k = 0; k < up.Count; k++)
                if (up[k].Next < byCall.Count && up[k].Free > 0)
                {
                    seats += up[k].Free;
                    first = Math.Min(first, up[k].Next);
                }
            for (int i = 1; i < byCall.Count; i++)
                seats -= byCall[i].Waiting + byCall[i].Coming;
            for (int i = 1; i < byCall.Count; i++)
            {
                int taken = i >= first ? Math.Max(0, Math.Min(seats, byCall[i].Asking)) : 0;
                seats -= taken;
                left += byCall[i].Asking - taken;
            }
            return left;
        }

        /// <summary>The people of a route as its fleet needs them: at the home's stop those of the home, all others in OnWay.</summary>
        public static People Combine(IReadOnlyList<People> byCall, IReadOnlyList<OnRoad> up)
        {
            People all = byCall[0];
            for (int i = 1; i < byCall.Count; i++)
            {
                all.Aboard += byCall[i].Aboard;
                all.Fetch += byCall[i].Fetch;
                all.Up += byCall[i].Up;
            }
            all.OnWay = Uncovered(byCall, up);
            all.Far = StillAsking(byCall, up);
            all.Asking += all.Far;
            return all;
        }

        /// <summary>The guests at the hill, of all stops of a route: each of its buses takes them home.</summary>
        public static Home Combine(IReadOnlyList<Home> byCall)
        {
            Home all = byCall[0];
            for (int i = 1; i < byCall.Count; i++)
            {
                all.FirstIn = SkiBusRideRules.Sooner(all.FirstIn, byCall[i].FirstIn);
                if (all.Ends == null || byCall[i].Ends == null)
                    all.Ends = all.Ends ?? byCall[i].Ends;
                else
                {
                    var ends = new List<double>(all.Ends);
                    ends.AddRange(byCall[i].Ends);
                    all.Ends = ends;
                }
                all.LastIn = Math.Max(all.LastIn, byCall[i].LastIn);
                all.Ready += byCall[i].Ready;
                all.Waiting += byCall[i].Waiting;
                all.Skiing += byCall[i].Skiing;
                all.Longest = Math.Max(all.Longest, byCall[i].Longest);
            }
            return all;
        }

        /// <summary>So many people may sit in the bus that loads at the home: the other seats are for those further on.</summary>
        public static int SeatsHere(in People route) => Math.Max(0, route.Seats - route.OnWay);

        /// <summary>The seats that the people of one stop are offered. <paramref name="free"/>: of the whole route, with everybody counted who waits or comes
        /// (Lead.Seats). Every stop can count on an equal part as long as people there ask for it: the bus comes later to a stop near the hill, so they are
        /// told last.</summary>
        public static int SeatsAt(int free, IReadOnlyList<People> byCall, int call)
        {
            int all = Math.Max(0, free), kept = 0;
            for (int i = 0; i < byCall.Count; i++)
                all += byCall[i].Waiting + byCall[i].Coming;
            for (int i = 0; i < byCall.Count; i++)
                kept += i == call ? 0 : Math.Min(byCall[i].Asking, Math.Max(0, all / byCall.Count - byCall[i].Waiting - byCall[i].Coming));
            return kept == 0 ? free : Math.Max(0, free - kept);
        }

        /// <summary>The bus on the way up that a stop's people can still catch: the last one that has not been there and has a seat left, when everybody who
        /// waits or comes at the other stops has one. <paramref name="seats"/>: those seats. -1: none.</summary>
        public static int Passing(IReadOnlyList<People> byCall, IReadOnlyList<OnRoad> up, int call, out int seats)
        {
            int best = -1;
            seats = 0;
            for (int k = 0; k < up.Count && call > 0; k++)
                if (up[k].Next <= call && up[k].Free > 0)
                {
                    seats += up[k].Free;
                    if (best < 0 || up[k].Next < up[best].Next || up[k].Next == up[best].Next && up[k].ToNext > up[best].ToNext)
                        best = k;
                }
            for (int i = 1; i < byCall.Count; i++)
                seats -= byCall[i].Waiting + byCall[i].Coming;
            return seats > 0 ? best : -1;
        }

        // ---------------------------------------------------------------- the calls

        /// <summary>The next call on the way up after <paramref name="call"/>: a stop where somebody waits, comes or wants to go, while a seat is free. Far from
        /// the home nobody sets out before the bus has left there. The number of calls = the hill.</summary>
        public static int NextUp(int call, IReadOnlyList<People> byCall, int free)
        {
            for (int i = call + 1; i < byCall.Count && free > 0; i++)
                if (byCall[i].Waiting + byCall[i].Coming + byCall[i].Asking > 0)
                    return i;
            return byCall.Count;
        }

        /// <summary>The next call on the way home before <paramref name="call"/>: a stop where somebody aboard gets off. The bus sleeps at the home, 0.</summary>
        public static int NextDown(int call, IReadOnlyList<int> getOff)
        {
            for (int i = Math.Min(call, getOff.Count) - 1; i > 0; i--)
                if (getOff[i] > 0)
                    return i;
            return 0;
        }

        /// <summary>A bus that stands at a call drives on. Up: it is full, or all are aboard and nobody comes within CallStand. Home: they have got off.</summary>
        public static bool LeavesCall(bool up, double stood, in People here, int aboard, int seats, int gettingOff)
        {
            if (!up)
                return gettingOff == 0;
            return aboard >= seats || here.Waiting == 0 && (here.Coming == 0 || stood >= CallStand) || stood >= 2.0 * CallStand;
        }

        /// <summary>Where the people of a removed stop get off: at the next stop of the bus on the way home. <paramref name="gone"/>: its call. -1: the home is
        /// gone, and its buses with it.</summary>
        public static int GetOffAt(int gone) => gone - 1;

        // ---------------------------------------------------------------- what the people are told

        /// <summary>The hours until a bus on the way home is at the home. <paramref name="toCall"/>: to its next call, which has <paramref name="share"/> of the
        /// way from the hill. <paramref name="down"/>: the whole ride.</summary>
        public static double RestHome(double toCall, double share, double down) => toCall + (1.0 - share) * down;

        /// <summary>The hours of a bus on the way up until its next call. Right after a departure the game has no road for it yet (<paramref name="restM"/> NaN). Then it is the part of
        /// the ride between the call it has left (<paramref name="left"/>, 1 = the home) and that one (<paramref name="next"/>).</summary>
        public static double ToCall(double restM, double roadM, double ride, double left, double next) =>
            double.IsNaN(restM) ? ride * Math.Max(0.0, left - next) : SkiBusPlanRules.RestHours(restM, roadM, ride);

        /// <summary>A bus on the way up as a stop ahead of it has it (Passing). <paramref name="toCall"/>: the hours until it is there.</summary>
        public static Offer OfferOf(in Offer home, double hour, Both share, double toCall, int seats)
        {
            Offer offer = OfferAt(home, hour, share);
            offer.Ready = offer.Latest = hour + toCall;
            offer.Seats = seats;
            offer.MoreSeats = 0;
            offer.Runs = offer.Sure = true;
            return offer;
        }

        /// <summary>The run <paramref name="home"/> of the home as a stop on the way has it. The bus waits at the home for people there, so it can come later
        /// than Ready, and never before it. At the stop it waits for CallStand only: who would come later is told the next run.</summary>
        public static Offer OfferAt(in Offer home, double hour, Both share)
        {
            Offer offer = home;
            if (share.Up == 1.0 && share.Home == 1.0)
                return offer;
            offer.Ready = Math.Max(hour, home.Ready) + home.Up * (1.0 - share.Up);
            offer.Latest = offer.Ready;
            offer.Waits = CallStand;
            offer.Up = home.Up * share.Up;
            offer.Home = home.Home * share.Home;
            offer.Night = home.Night * share.Home;
            return offer;
        }

        /// <summary>The next bus for the board of a stop on the way. <paramref name="its"/>: its run, <paramref name="passing"/> when that bus has left the home. Else the bus
        /// leaves there at <paramref name="leaves"/>, below 0: no run is planned. <paramref name="bus"/>: the one that stands at the stop now, 0 = none.</summary>
        public static SkiBusBoard.Next NextAt(in Offer its, bool passing, double leaves, double up, Both share, double hour, int bus, ref SkiBusBoard.Kept kept)
        {
            double at = bus != 0 ? hour : passing ? its.Ready : leaves < 0.0 ? -1.0 : leaves + up * (1.0 - share.Up);
            var next = new SkiBusBoard.Next { Hour = at < 0.0 ? -1.0 : SkiBusBoard.NoLater(at), Seats = its.Seats };
            return kept.Say(next, hour, bus, bus != 0, 0.0, 2.0 * CallStand + SkiBusBoard.Kept.Past);
        }
    }
}
