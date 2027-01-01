// A Ski Bus Stop with up to four buses: what each one does next, when another one is made, and how many seats the next run has.
// Every bus keeps the timetable of SkiBusRideRules. What differs is only what it sees: the people whom the other buses do not take. At each end
// one bus at a time takes people (Loads), and the next one stands its time after that, so they leave one after the other. Every bus
// sleeps at the stop when it has a place there (GoesToSleep), so a jam or an accident in the night costs the morning nothing.
// With one bus every answer is the one SkiBusRideRules gives (tests/ResortBatch "bus fleet").
// Pure file: System only. Engine notes: EngineNotes/SkiCoachSystem.md

using System;
using System.Collections.Generic;
using At = SkiResortMod.Systems.SkiBusPlanRules.At;
using Day = SkiResortMod.Systems.SkiBusRideRules.Day;
using Home = SkiResortMod.Systems.SkiBusRideRules.Home;
using Order = SkiResortMod.Systems.SkiBusRideRules.Order;
using People = SkiResortMod.Systems.SkiBusRideRules.People;
using RideTimes = SkiResortMod.Systems.SkiBusRideRules.RideTimes;

namespace SkiResortMod.Systems
{
    public static class SkiBusFleetRules
    {
        public const int MaxBuses = 4;

        /// <summary>SkiSetting.BusCount as it counts: the first bus belongs to the stop.</summary>
        public static int Owned(int saved) => Math.Max(1, Math.Min(MaxBuses, saved));

        /// <summary>The most buses a stop can own: as many as find a place at its curb, and those it has.</summary>
        public static int MostOwned(int places, int owned) => Math.Max(Owned(places), Owned(owned));

        /// <summary>One bus on the road.</summary>
        public struct Bus
        {
            public At Where;       // Stop, Hill: it stands there. Down, Up: on the way there
            public bool Able;      // it can drive now
            public bool Loads;     // of the buses at this end the one that takes people
            public bool HasPlace;  // a place of its own at the end it stands at
            public bool CanStand;  // at the hill: false at a road end, where it would stand in the lane
            public int Up, Home;   // aboard, by their direction
            public double Stood;   // hours at its end, for one that loads: since the bus before it left. On the road: since it left
            public double Rest;    // Down: the hours it still needs
        }

        /// <summary>The bus at this end that takes people: one that has begun, then one that is empty, then the lowest <paramref name="order"/>. One that cannot
        /// drive comes last. -1: none.</summary>
        public static int Loader(IReadOnlyList<Bus> buses, IReadOnlyList<int> order, At end)
        {
            int best = -1, bestRank = 0;
            for (int i = 0; i < buses.Count; i++)
            {
                Bus b = buses[i];
                if (b.Where != end)
                    continue;
                int begun = end == At.Stop ? b.Up : b.Home, leaving = end == At.Stop ? b.Home : b.Up;
                int rank = !b.Able ? 4 : begun > 0 && leaving == 0 ? 0 : leaving > 0 ? 3 : b.HasPlace ? 1 : 2;
                if (best < 0 || rank < bestRank || rank == bestRank && order[i] < order[best])
                {
                    best = i;
                    bestRank = rank;
                }
            }
            return best;
        }

        /// <summary>The other buses that can drive and are at <paramref name="where"/>.</summary>
        private static int Others(IReadOnlyList<Bus> buses, int its, At where)
        {
            int n = 0;
            for (int i = 0; i < buses.Count; i++)
                n += i != its && buses[i].Able && buses[i].Where == where ? 1 : 0;
            return n;
        }

        private static int FreeAtStop(IReadOnlyList<Bus> buses, int its, int seats)
        {
            int free = 0;
            for (int i = 0; i < buses.Count; i++)
                free += i != its && buses[i].Able && buses[i].Where == At.Stop ? Math.Max(0, seats - buses[i].Up) : 0;
            return free;
        }

        /// <summary>Empty buses leave the hill for the stop this long one after the other.</summary>
        public const double Gap = 0.25;

        /// <summary>A bus that is not on the road starts for the stop, at any hour of a season's day, when the buses at the hill and on the way up have seats
        /// for every guest who is there.</summary>
        private static bool GoesToSleep(in Day day, in Home home, IReadOnlyList<Bus> buses) => IsSpare(day, home, buses) && !JustLeft(buses);

        private static bool IsSpare(in Day day, in Home home, IReadOnlyList<Bus> buses) =>
            day.Runs && day.NightAtStop && home.Ready + home.Skiing + PeopleUp(buses, At.Hill) <= (Others(buses, -1, At.Hill) + Others(buses, -1, At.Up)) * home.Seats;

        /// <summary>A bus has just started for the stop.</summary>
        private static bool JustLeft(IReadOnlyList<Bus> buses)
        {
            for (int i = 0; i < buses.Count; i++)
                if (buses[i].Where == At.Down && buses[i].Stood < Gap)
                    return true;
            return false;
        }

        /// <summary>One more bus is wanted at the stop: for people whom the buses there and on the way down do not take, or for the first run of the
        /// day.</summary>
        private static bool Asked(in People people, IReadOnlyList<Bus> buses, int its, int seats, bool ranUp, bool byDay)
        {
            int down = Others(buses, its, At.Down);
            return people.Waiting + people.Coming + people.Asking + people.OnWay > FreeAtStop(buses, its, seats) + down * seats ||
                   !ranUp && byDay && down + Others(buses, its, At.Stop) == 0;
        }

        /// <summary>A powder day can have an early run here: a second bus can stand at the stop for the people who get up later. Not on a route with more stops:
        /// more guests come up, but too many wait more than 2 hours at a stop, or too long for the way home.</summary>
        public static bool HasEarlyRun(int owned, int places, int stops = 1) => stops <= 1 && Math.Min(owned, places) >= 2;

        /// <summary>After the early run of a powder day an empty bus goes down again before anybody asks: when they do, it is too late for one more run.</summary>
        private static bool GoesAgain(in Day day, double hour, bool ranUp, in Home home, IReadOnlyList<Bus> buses, int its) =>
            day.EarlyLeave < day.FirstLeave && ranUp && hour < SkiBusRideRules.MorningEnds && buses[its].Home + home.Waiting + Others(buses, its, At.Down) + Others(buses, its, At.Hill) == 0;

        /// <summary>The bus <paramref name="its"/> takes the early run of a powder day: it loads for the first run, and another bus stands there for the people
        /// who get up later.</summary>
        public static bool IsEarly(in Day day, bool ranUp, IReadOnlyList<Bus> buses, int its) =>
            day.EarlyLeave < day.FirstLeave && !ranUp && its >= 0 && buses[its].Loads && buses[its].Where == At.Stop && Others(buses, its, At.Stop) > 0;

        private static bool ByDay(in Day day, double hour) => day.Runs && hour >= day.Start && hour < day.LastBus;

        /// <summary>What the bus <paramref name="its"/>, which stands at an end, does now. <paramref name="people"/> and <paramref name="home"/> are those of
        /// the whole stop (home.Ready with everybody who sits in a bus at the hill). <paramref name="freePlace"/>: a place at the stop is free for it.
        /// <paramref name="parks"/>: its stand begins with the next guest.</summary>
        public static Order Decide(in Day day, in RideTimes times, double hour, bool ranUp, in People people, in Home home, IReadOnlyList<Bus> buses, int its, bool freePlace, out bool parks)
        {
            Bus bus = buses[its];
            int seats = people.Seats;
            parks = false;
            if (bus.Where == At.Stop)
            {
                if (!bus.HasPlace && bus.Up == 0 && !bus.Loads)
                    return bus.Stood >= SkiBusRideRules.MinStand ? Order.Go : Order.Hold;   // it only brought people home: no room to stay
                if (KeepsSeats(day, hour, people, buses, its))
                    return Order.Hold;
                People its1 = PeopleOf(day, times, hour, people, buses, its);
                parks = SkiBusRideRules.Parks(day, times, hour, ranUp, its1);
                bool early = bus.Up + its1.OnWay > 0 && IsEarly(day, ranUp, buses, its);   // empty it waits for the usual hour
                return parks ? Order.Hold : SkiBusRideRules.AtStop(early ? SkiBusRideRules.Early(day) : day, times, hour, bus.Stood, its1, ranUp || early);
            }
            Day tonight = day;
            tonight.NightAtStop &= freePlace;
            // Who loads goes down for people who ask only when no other bus can.
            bool asked = freePlace && (!bus.Loads || Others(buses, its, At.Hill) == 0) &&
                         (Asked(people, buses, its, seats, ranUp, ByDay(day, hour)) || ByDay(day, hour) && !ranUp && !home.Any || GoesAgain(day, hour, ranUp, home, buses, its));
            Order order = SkiBusRideRules.AtHill(tonight, times, hour, bus.Stood, bus.CanStand, asked, LeavesWith(times, hour, home, buses, its));
            return order == Order.Go && bus.Home == 0 && bus.CanStand && JustLeft(buses) ? Order.Hold : order;   // empty buses go one by one too
        }

        /// <summary>An empty bus waits behind the one that loads, and people who are on the way to the stop or wait there have their seats in it (LeadOf counts them). So it does not drive up
        /// for guests at the hill: the bus before it leaves at its latest hour and is there for them. After the last bus home they come first again.</summary>
        private static bool KeepsSeats(in Day day, double hour, in People people, IReadOnlyList<Bus> buses, int its) =>
            day.Runs && hour < day.LastBus && !buses[its].Loads && buses[its].Up == 0 && people.Waiting + people.Coming + people.OnWay > FreeAtStop(buses, its, people.Seats);

        /// <summary>The guests as this bus sees them when it may leave (HomeOf). At the hour on the board another bus takes the rest too when it can be here
        /// within MostEveningWait. It may stand in town: with guests who wait at the hill it drives up at once.</summary>
        public static Home LeavesWith(in RideTimes times, double hour, in Home home, IReadOnlyList<Bus> buses, int its)
        {
            Home h = HomeOf(home, buses, its, OthersUp(buses, its) * home.Seats);
            if (!h.Due || h.Covered || !buses[its].Loads)
                return h;
            int seats = 0;
            for (int i = 0; i < buses.Count; i++)
                seats += i != its && buses[i].Able && ThereIn(times, hour, 0.0, buses[i]) <= SkiBusRideRules.MostEveningWait ? home.Seats : 0;
            h.Covered = home.Stay + home.Skiing + ComeUp(buses) <= seats;
            return h;
        }

        /// <summary>The people in the buses on the way up, and those who have just come and are still getting off. They need a ride home too.</summary>
        private static int ComeUp(IReadOnlyList<Bus> buses) => PeopleUp(buses, At.Up) + PeopleUp(buses, At.Hill);

        private static int PeopleUp(IReadOnlyList<Bus> buses, At where)
        {
            int n = 0;
            for (int i = 0; i < buses.Count; i++)
                n += buses[i].Where == where ? buses[i].Up : 0;
            return n;
        }

        /// <summary>The hours until this bus is at the hill. <paramref name="wanted"/>: the hours until the first guest waits there, before which none leaves the stop for
        /// him. Infinite: it is late on its way up, and nobody can tell.</summary>
        private static double ThereIn(in RideTimes times, double hour, double wanted, in Bus bus)
        {
            if (bus.Where == At.Hill)
                return 0.0;
            if (bus.Where == At.Up)
            {
                double left = times.Up(hour - bus.Stood) - bus.Stood;
                return left >= 0.0 ? left : double.PositiveInfinity;
            }
            double starts = Math.Max(wanted, bus.Where == At.Down ? bus.Rest : 0.0) + SkiBusRideRules.MinStand;
            return starts + times.Up(hour + starts);
        }

        /// <summary>The other buses that are at the hill or on the way there.</summary>
        private static int OthersUp(IReadOnlyList<Bus> buses, int its) => Others(buses, its, At.Hill) + Others(buses, its, At.Up);

        /// <summary>The people of the stop as this bus there sees them.</summary>
        private static People PeopleOf(in Day day, in RideTimes times, double hour, in People people, IReadOnlyList<Bus> buses, int its)
        {
            People p = people;
            int up = OthersUp(buses, its) * people.Seats;
            p.Aboard = buses[its].Up;
            p.Fetch = Math.Max(0, people.Fetch - up);
            p.Up = Math.Max(0, people.Up - up);
            if (!buses[its].Loads)
            {
                p.Waiting = p.Coming = p.OnWay = p.Far = 0;
                p.Named = 0.0;   // the board names the hour of the bus that loads
            }
            if (!buses[its].Loads || NextTakes(day, times, hour, buses, its))
                p.Comes = null;   // nobody has to reach this bus
            return p;
        }

        /// <summary>Another bus can still take people from the stop to the hill today: one that stands there, or one that comes down in time.</summary>
        private static bool NextTakes(in Day day, in RideTimes times, double hour, IReadOnlyList<Bus> buses, int its)
        {
            for (int i = 0; i < buses.Count; i++)
            {
                if (i == its || !buses[i].Able || buses[i].Where != At.Stop && buses[i].Where != At.Down)
                    continue;
                double leave = Math.Max(day.FirstLeave, hour + buses[i].Rest + SkiBusRideRules.MinStand);
                if (buses[i].Where == At.Stop || leave + times.Up(leave) <= day.LastArrive)
                    return true;
            }
            return false;
        }

        /// <summary>So many people may sit in the bus <paramref name="its"/> that loads at the stop. The other seats are for the people further on. When it is the
        /// last bus, the guests of this stop come first: it stands here at the hour that they were told.</summary>
        public static int SeatsHere(in Day day, in RideTimes times, double hour, in People people, IReadOnlyList<Bus> buses, int its)
        {
            int here = SkiBusRouteRules.SeatsHere(people);
            return its < 0 || people.OnWay == 0 || NextTakes(day, times, hour, buses, its) ? here : Math.Max(here, Math.Min(people.Seats, buses[its].Up + people.Waiting + people.Coming));
        }

        /// <summary>The bus <paramref name="its"/> stands at the stop after its latest hour, for a guest who is nearly there (SkiBusRideRules.WaitsForLast).</summary>
        public static bool WaitsForLast(in Day day, in RideTimes times, double hour, in People people, IReadOnlyList<Bus> buses, int its) =>
            its >= 0 && SkiBusRideRules.WaitsForLast(day, times, hour, buses[its].Stood, PeopleOf(day, times, hour, people, buses, its));

        /// <summary>The guests as this bus sees them. The one that loads sees all of them, and that others are there for the rest. Another one sees those
        /// for whom the others have no seat, and its own people.</summary>
        private static Home HomeOf(in Home home, IReadOnlyList<Bus> buses, int its, int otherSeats)
        {
            Bus bus = buses[its];
            Home h = home;
            int skiing = home.Skiing + PeopleUp(buses, At.Hill);
            if (bus.Loads)
            {
                h.Ready = home.Waiting + bus.Home;
                h.Covered = otherSeats > 0 && home.Stay + skiing <= otherSeats;
                return h;
            }
            h.Ready = bus.Home;
            h.Waiting = 0;
            h.Skiing = bus.Home > 0 ? 0 : Math.Max(0, home.Ready + skiing - otherSeats);
            return h;
        }

        /// <summary>The next bus home, for the board at the hill: the hour at which it plans to leave, and its free seats. SkiBusBoard.Kept makes this a promise while the bus
        /// stands there. With no bus at the hill it is the one that can be there first. Hour -1, the board is dark: no guest has a plan that is still to come, the
        /// buses are late, or none drives.</summary>
        /// <param name="people">Those in town. The bus that loads for them leaves at its own hour, and one that keeps their seats (KeepsSeats) does not come for the guests at the hill.</param>
        /// <param name="up">The hour on the board in town (NextUp), below 0: none. That bus is at the hill sooner than one that is sent for a guest of the afternoon.</param>
        public static SkiBusBoard.Next NextHome(in Day day, in RideTimes times, double hour, in Home home, IReadOnlyList<Bus> buses, int loader, in People people = default, double up = -1.0)
        {
            var next = new SkiBusBoard.Next { Seats = Math.Max(0, home.Seats - home.Waiting - (loader >= 0 ? buses[loader].Home : 0)) };
            if (loader >= 0)
            {
                // the people on the way up count here: with them the other buses may be too small
                int others = OthersUp(buses, loader) * home.Seats, over = home.Skiing + ComeUp(buses) - others;
                Home h = HomeOf(home, buses, loader, others);
                h.Covered = others > 0 && over <= 0;
                h.CoverIn = others > 0 ? EndsAfter(home, over) : double.PositiveInfinity;
                next.Hour = buses[loader].Able ? SkiBusRideRules.HomeBy(day, times, hour, Math.Max(0.0, SkiBusRideRules.MinStand - buses[loader].Stood), h) : -1.0;
                return next;
            }
            Home all = home;
            all.Covered = buses.Count > 1;
            all.CoverIn = double.PositiveInfinity;
            next.Hour = SkiBusRideRules.HomeBy(day, times, hour, 0.0, all);
            double there = buses.Count == 0 ? 0.0 : double.PositiveInfinity;   // one is made at the hill for them (StartNow)
            bool named = up >= hour && up < 24.0, comes = people.Waiting + people.Coming + people.OnWay > 0;
            for (int i = 0; i < buses.Count; i++)
                if (buses[i].Able && !(buses[i].Where == At.Stop && (buses[i].Loads ? named && (comes || buses[i].Up > 0) : KeepsSeats(day, hour, people, buses, i))))
                    there = Math.Min(there, ThereIn(times, hour, home.Ready > 0 ? 0.0 : home.FirstIn, buses[i]) + SkiBusRideRules.MinStand);
            if (named)
                there = Math.Min(there, up - hour + times.Up(up) + SkiBusRideRules.MinStand);
            next.Hour = next.Hour < 0.0 || double.IsInfinity(there) ? -1.0 : Math.Max(next.Hour, SkiBusBoard.NoSooner(hour + there));
            return next;
        }

        /// <summary>In town a bus can stand for LastWait after its hour. The hour stays a little longer than that, so the bus leaves first.</summary>
        private const double TownPast = SkiBusRideRules.LastWait + 0.1;

        /// <summary>Before the first run a guess on the board changes only when it is this far off.</summary>
        private const double NightDrift = 0.5;

        /// <summary>The next bus to the hill, for the board in town and the hub's card: the hour by which it leaves, and its free seats. <paramref name="kept"/> makes this a
        /// promise while the bus <paramref name="loader"/> stands there, and its runs <paramref name="loads"/> and <paramref name="offer"/>, which the people are told, keep it.
        /// Hour -1: no run is planned. A bus that waits for its first guest leaves with him, at an hour that nobody knows yet. Over 24: tomorrow.</summary>
        /// <param name="id">Which bus loads, for Kept. 0: none.</param>
        /// <param name="lead">The bus of <paramref name="offer"/>, -1: one that is not on the road yet.</param>
        /// <param name="room">How many more people the stop may take today (LeadOf). The board shows no seat that nobody gets.</param>
        public static SkiBusBoard.Next NextUp(in Day day, in RideTimes times, double hour, bool ranUp, in People people, IReadOnlyList<Bus> buses, int loader, int id, int lead,
            ref SkiBusPlanRules.Offer offer, ref SkiBusPlanRules.Offer loads, ref SkiBusBoard.Kept kept, int room = int.MaxValue)
        {
            var next = new SkiBusBoard.Next { Hour = -1.0, Seats = people.Seats };
            if (!day.Runs)
            {
                kept = default;
                return next;
            }
            People p = loader >= 0 ? PeopleOf(day, times, hour, people, buses, loader) : people;
            p.Named = kept.For(hour, id);
            bool stays = loader >= 0 && p.Keeps(hour), stands = loader >= 0 && (loads.Runs || stays || p.Named > hour);
            SkiBusPlanRules.Offer run = stands ? loads : offer;
            // the first run of the day leaves in any case. Later a bus comes for people only
            bool planned = run.Ready <= day.FirstLeave || p.Waiting + p.Coming + p.OnWay + p.Far > 0 ||
                           (stands ? p.Aboard > 0 : !ranUp || people.Asking > 0 || lead >= 0 && buses[lead].Where == At.Down);
            if (stands || run.Runs)
            {
                next.Hour = planned && run.Runs ? run.Latest : -1.0;
                next.Seats = Math.Min(run.Seats, Math.Max(0, room));
            }
            else
                next.Hour = 24.0 + SkiBusRideRules.LatestLeave(day, times, day.FirstLeave);
            // A bus that comes home at night in a traffic jam: its pace changes all the time. The board has the hour of the plan while the rest of the road leaves time for it.
            bool night = !stands && !ranUp && hour < SkiBusRideRules.LatestLeave(day, times, day.FirstLeave);
            if (night && next.Hour >= 0.0 && run.Runs && lead >= 0 && buses[lead].Where == At.Down)
                next.Hour = SkiBusRideRules.LatestLeave(day, times, Math.Max(day.FirstLeave, hour + buses[lead].Rest + SkiBusRideRules.MinStand));
            next = kept.Say(next, hour, stands ? id : 0, stays, stands ? run.Ready : double.PositiveInfinity, TownPast, night ? NightDrift : SkiBusBoard.Kept.Drift);
            next.Hour = next.Hour < 0.0 ? -1.0 : SkiBusBoard.NoLater(next.Hour);   // it leaves up to StepMin after the hour on the board, never before
            double named = kept.For(hour, id);
            if (named <= 0.0)
                return next;
            loads = SkiBusPlanRules.By(loads, day, times, hour, named);
            if (lead == loader)
                offer = SkiBusPlanRules.By(offer, day, times, hour, named);
            return next;
        }

        /// <summary>The hours until so many guests have ended their day as planned.</summary>
        private static double EndsAfter(in Home home, int guests)
        {
            if (guests <= 0)
                return 0.0;
            if (home.Ends == null || guests >= home.Ends.Count)
                return home.LastIn;
            var ends = new List<double>(home.Ends);
            ends.Sort();
            return ends[guests - 1];
        }

        /// <summary>The guests of a stop end their day now: its last bus goes home with everybody.</summary>
        public static bool CallsAll(in Day day, in RideTimes times, double hour, in Home home, IReadOnlyList<Bus> buses, int loader)
        {
            Home h = home;
            h.Covered = loader >= 0 && home.Skiing + PeopleUp(buses, At.Hill) <= (Others(buses, loader, At.Hill) + Others(buses, loader, At.Up)) * home.Seats && home.Skiing > 0;
            return SkiBusRideRules.CallsAll(day, times, hour, h);
        }

        /// <summary>Where a bus is made now.</summary>
        public enum Start : byte { None = 0, Stop = 1, Hill = 2 }

        /// <summary>What a stop knows of the roads between it and the hill, one way and the other. A bus from the hill drives on the answer of a search. One that starts at the stop
        /// needs none, so the stop searches itself after no road led a bus to its end, and until one is found.</summary>
        public struct Roads
        {
            private bool m_NoUp, m_NoDown, m_AskUp, m_AskDown;

            /// <summary>The last search found no road. Nobody is sent to the stop.</summary>
            public bool None => m_NoUp || m_NoDown;
            /// <summary>The same for the way home only.</summary>
            public bool NoneDown => m_NoDown;

            /// <summary>A bus was removed because no road led to its end.</summary>
            public void Lost(bool up)
            {
                m_AskUp |= up;
                m_AskDown |= !up;
            }

            /// <summary>True: a search comes first, before a bus is made at the stop. <paramref name="at"/>: where one is due now. One from the hill needs the way down.</summary>
            public bool Search(Start at, out bool up)
            {
                bool down = at == Start.Hill || m_NoDown || m_AskDown;
                up = !down && (m_NoUp || m_AskUp);
                return down || up;
            }

            /// <summary>A search found a road, or a bus has come to its end.</summary>
            public void Found(bool up)
            {
                if (up)
                    m_NoUp = m_AskUp = false;
                else
                    m_NoDown = m_AskDown = false;
            }

            public void Failed(bool up)
            {
                Found(up);
                m_NoUp |= up;
                m_NoDown |= !up;
            }
        }

        /// <summary>The buses that wait in the lodge at the hill are never more than those that the stop owns and that are not on the road.</summary>
        public static int InLodge(int inLodge, int owned, int onRoad) => Math.Max(0, Math.Min(inLodge, owned - onRoad));

        /// <summary>After a load by day: today's first run has left the stop before it. A bus is on its way up with people, or guests of the stop are at the hill.</summary>
        public static bool HasRunUp(in Day day, double hour, in Home home, IReadOnlyList<Bus> buses) =>
            day.Runs && hour >= day.EarlyLeave && hour < day.LastBus && home.Ready + home.Skiing + ComeUp(buses) > 0;

        /// <summary>A stop that owns more buses than are on the road. One that waits in the lodge (<paramref name="inLodge"/>) starts there, when it is due. A new one stands at
        /// the stop as soon as the season's day allows it: a ride down would cost its first day. For guests who wait at the hill now it comes from the hill. When the buses on the
        /// road cannot take home everybody who still skis, and it is too late to drive up from the stop, it waits until they need it.</summary>
        /// <param name="ownPlace">A place at the stop is free where it can begin: in a bay or at the curb.</param>
        public static Start StartNow(in Day day, in RideTimes times, double hour, bool ranUp, in People people, in Home home, IReadOnlyList<Bus> buses, int inLodge, bool freePlace, bool ownPlace)
        {
            bool due = Due(day, times, hour, ranUp, people, home, buses, freePlace);
            if (inLodge > 0 || !ownPlace)
                return due ? Start.Hill : Start.None;
            if (IsSpare(day, home, buses))
                return Start.Stop;
            if (Due(day, times, hour, true, people, home, buses, freePlace: false))
                return Start.Hill;
            return due || TakesHome(day, times, hour, home, buses) ? Start.Stop : Start.None;
        }

        /// <summary>The guests at the hill have a way home today also when a new bus stands at the stop.</summary>
        private static bool TakesHome(in Day day, in RideTimes times, double hour, in Home home, IReadOnlyList<Bus> buses)
        {
            int able = 0;
            for (int i = 0; i < buses.Count; i++)
                able += buses[i].Able ? 1 : 0;
            return day.Runs && day.NightAtStop && able > 0 &&
                   (home.Ready + home.Skiing + ComeUp(buses) <= able * home.Seats || hour + times.Up(hour) + SkiBusRideRules.MinStand <= day.LastBus);
        }

        /// <summary>A stop that owns more buses than are on the road needs one that starts at the hill now. <paramref name="freePlace"/>: at the stop.</summary>
        public static bool Due(in Day day, in RideTimes times, double hour, bool ranUp, in People people, in Home home, IReadOnlyList<Bus> buses, bool freePlace)
        {
            if (freePlace && GoesToSleep(day, home, buses))
                return true;
            int left = 0;   // seats for those who wait at the lodge: none in a bus that drives down
            for (int i = 0; i < buses.Count; i++)
                left += !buses[i].Able || buses[i].Where == At.Down ? 0 : Math.Max(0, people.Seats - (buses[i].Where == At.Hill ? buses[i].Home : 0));
            bool asked = people.Waiting + people.Coming + people.Asking + people.OnWay > FreeAtStop(buses, -1, people.Seats) + Others(buses, -1, At.Down) * people.Seats;
            Home h = home;
            h.Ready = Math.Max(0, home.Waiting - left);
            h.Covered = left > 0;
            h.Held = 0.0;   // it drives up first
            return SkiBusRideRules.Due(day, times, hour, ranUp || buses.Count > 0 || !freePlace, asked && freePlace, h);
        }

        /// <summary>The next run that has seats.</summary>
        public struct Lead
        {
            public At Where;       // where its bus is
            public int Bus;        // -1: a bus that is not on the road yet, or one at the hill
            public int Seats;      // free, less the people at the stops and on the way there
            public int MoreSeats;  // later runs of the other buses
        }

        /// <summary>First the buses at the stop, then those on the way down in the order they come, then the rest. <paramref name="room"/>: how many people
        /// the stop may still take today (SkiBusRideRules.EveningSeats). <paramref name="another"/>: a bus that starts at the hill now is still worth it.</summary>
        public static Lead LeadOf(in People people, IReadOnlyList<Bus> buses, int owned, int loader, int room, bool another)
        {
            int seats = people.Seats, free = -people.Waiting - people.Coming - people.OnWay, stand = 0, down = 0, used = 0;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Where == At.Stop)
                {
                    free += Math.Max(0, seats - buses[i].Up);
                    stand++;
                }
                down += buses[i].Where == At.Down ? 1 : 0;
            }
            var lead = new Lead { Where = At.Stop, Bus = loader };
            if (stand == 0 || free <= 0 && down > 0)
            {
                double last = double.NegativeInfinity;
                int lastBus = -1;
                while (used < down && (used == 0 || free <= 0))
                {
                    int next = -1;
                    for (int i = 0; i < buses.Count; i++)
                        if (buses[i].Where == At.Down && (buses[i].Rest > last || buses[i].Rest == last && i > lastBus) && (next < 0 || buses[i].Rest < buses[next].Rest))
                            next = i;
                    if (next < 0)
                        break;
                    last = buses[next].Rest;
                    lastBus = next;
                    free += seats;
                    used++;
                    lead.Where = At.Down;
                    lead.Bus = next;
                }
                if (used == 0)
                {
                    free += seats;
                    used = 1;
                    lead.Bus = -1;
                    lead.Where = At.None;
                    for (int i = 0; i < buses.Count; i++)
                        if (lead.Bus < 0 || buses[i].Where == At.Hill && buses[lead.Bus].Where == At.Up)
                        {
                            lead.Bus = i;
                            lead.Where = buses[i].Where;
                        }
                }
            }
            lead.Seats = Math.Min(free, room);
            int more = Math.Max(0, owned - stand - used);
            bool comes = another || down > (lead.Where == At.Down ? used : 0);
            lead.MoreSeats = more > 0 && comes ? Math.Max(0, Math.Min(more * seats, room - Math.Max(0, lead.Seats))) : 0;
            return lead;
        }

        /// <summary>A sold bus leaves empty and at an end only. Of the buses that can go, one that takes no people goes first, and one at the hill before
        /// one at the stop. The one that takes people stays while somebody is on the way to it (<paramref name="toStop"/>, <paramref name="toHill"/>) or another
        /// bus is on the road. -1: none can go yet, or the stop owns them all.</summary>
        public static int Leaves(IReadOnlyList<Bus> buses, int owned, int toStop, int toHill)
        {
            int best = -1, bestRank = 0, onRoad = 0;
            for (int i = 0; i < buses.Count; i++)
                onRoad += buses[i].Where == At.Up || buses[i].Where == At.Down ? 1 : 0;
            for (int i = 0; i < buses.Count && buses.Count > owned; i++)
            {
                Bus b = buses[i];
                if (b.Up + b.Home > 0 || b.Where != At.Stop && b.Where != At.Hill || b.Loads && (onRoad > 0 || (b.Where == At.Stop ? toStop : toHill) > 0))
                    continue;
                int rank = (b.Loads ? 2 : 0) + (b.Where == At.Stop ? 1 : 0);
                if (best < 0 || rank <= bestRank)
                {
                    best = i;
                    bestRank = rank;
                }
            }
            return best;
        }
    }
}
