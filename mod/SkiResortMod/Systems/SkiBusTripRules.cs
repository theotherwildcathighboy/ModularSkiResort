// The rows of a Ski Bus Stop's departure board in the hub: one per bus that the stop owns, at most four, however many stops its route has.
// The first row is the run that the board at the building names (SkiBusFleetRules.NextUp). Only a bus that people on the way have filled can come before it.
// The other buses leave after it, one after the other, each by the latest hour of its own stand. A bus that is away and has no later run today shows where it is, not an hour.
// Pure file: System only (tests/ResortBatch "bus trips"). The rows go to the hub as SkiBusCard.Trips and Spots.

using System.Collections.Generic;
using At = SkiResortMod.Systems.SkiBusPlanRules.At;
using Bus = SkiResortMod.Systems.SkiBusFleetRules.Bus;
using Day = SkiResortMod.Systems.SkiBusRideRules.Day;
using RideTimes = SkiResortMod.Systems.SkiBusRideRules.RideTimes;

namespace SkiResortMod.Systems
{
    public static class SkiBusTripRules
    {
        /// <summary><paramref name="next"/>: the run on the board, Hour below 0 = none is planned. <paramref name="stuck"/>: per bus, in a traffic jam.
        /// <paramref name="loader"/>: the bus that takes people at the stop, -1 = none. <paramref name="booked"/>: the people who have a seat and are not aboard yet.
        /// <paramref name="room"/>: how many more the stop may take today, as its offers count (LeadOf). <paramref name="offered"/>: the bus on the way down of that run, -1 = none.</summary>
        public static void Fill(List<BusTrip> into, in Day day, in RideTimes times, double hour, in SkiBusBoard.Next next, IReadOnlyList<Bus> buses, IReadOnlyList<bool> stuck, int loader, int seats, int booked = 0, int room = int.MaxValue, int offered = -1)
        {
            into.Clear();
            if (!day.Runs || buses.Count == 0)
                return;
            bool planned = next.Hour >= 0.0;
            int lead = loader >= 0 ? loader : offered >= 0 ? offered : First(buses);
            bool comes = buses[lead].Where == At.Down;
            int late = 0;   // buses in town that have no run left today
            double before = hour;
            bool Full(int i) => comes && buses[i].Where == At.Down && Before(buses, i, lead) && buses[i].Able && !stuck[i];   // LeadOf has passed it over
            for (int i = comes && next.Hour < 24.0 ? NextOf(buses, At.Down, -1) : lead; i != lead; i = NextOf(buses, At.Down, i))
                if (Full(i))
                    Later(into, day, times, hour, buses[i], stuck[i], 0, planned ? next.Hour : 24.0, ref before, ref late);
            int named = into.Count;
            into.Add(new BusTrip
            {
                State = planned ? BusTripState.Leaves : BusTripState.WithGuests, Hour = planned ? next.Hour : -1.0, Free = next.Seats,
                Stuck = stuck[lead],
            });
            if (next.Hour >= 24.0)
            {
                Tomorrow(into, day, times, next.Hour, buses.Count - 1, seats);
                return;
            }
            before = planned && next.Hour > before ? next.Hour : before;
            foreach (At where in new[] { At.Stop, At.Down })
                for (int i = NextOf(buses, where, -1); i >= 0; i = NextOf(buses, where, i))
                    if (i != lead && !Full(i))
                        Later(into, day, times, hour, buses[i], stuck[i], System.Math.Max(0, seats - (where == At.Stop ? buses[i].Up : 0)), 24.0, ref before, ref late);
            int own = seats - (buses[lead].Where == At.Stop ? buses[lead].Up : 0) - booked, shown = System.Math.Max(0, next.Seats);
            Book(into, named + 1, comes ? shown : own, room - shown, comes ? 0 : own - shown);
            for (int i = 0; i < buses.Count; i++)
                if (i != lead && (buses[i].Where == At.Up || buses[i].Where == At.Hill))
                    into.Add(Away(buses[i], stuck[i]));
            if (late > 0)
            {
                double first = 24.0 + SkiBusRideRules.LatestLeave(day, times, day.FirstLeave);
                into.Add(new BusTrip { State = BusTripState.Leaves, Hour = first, Free = seats });
                Tomorrow(into, day, times, first, late - 1, seats);
            }
        }

        /// <summary>The row of a bus in town that leaves after <paramref name="before"/>, at <paramref name="most"/> at the latest.</summary>
        private static void Later(List<BusTrip> into, in Day day, in RideTimes times, double hour, in Bus bus, bool stuck, int free, double most, ref double before, ref int late)
        {
            if (stuck || !bus.Able)
            {
                into.Add(Away(bus, stuck));
                return;
            }
            double ready = System.Math.Max(day.FirstLeave, System.Math.Max(before, bus.Where == At.Down ? hour + bus.Rest : 0.0) + SkiBusRideRules.MinStand);
            if (!Leaves(day, times, ready, out double leaves))
            {
                late++;
                return;
            }
            before = System.Math.Min(leaves, most);
            into.Add(new BusTrip { State = BusTripState.Leaves, Hour = before, Free = free });
        }

        /// <summary>The people who do not fit into the first bus have their seats in the next ones, in the order in which these leave. <paramref name="first"/>: the free seats of the
        /// first bus, below 0 = so many go with a later one. The rows from <paramref name="from"/> on have together no more free seats than <paramref name="open"/>, and no more than
        /// their own and <paramref name="extra"/>.</summary>
        private static void Book(List<BusTrip> rows, int from, int first, int open, int extra)
        {
            int more = System.Math.Max(0, -first);
            for (int i = from; i < rows.Count; i++)
                extra += rows[i].State == BusTripState.Leaves ? rows[i].Free : 0;
            open = System.Math.Max(0, System.Math.Min(open, extra));
            for (int i = from; i < rows.Count; i++)
            {
                BusTrip row = rows[i];
                if (row.State != BusTripState.Leaves)
                    continue;
                int taken = System.Math.Min(more, row.Free);
                more -= taken;
                row.Free = System.Math.Min(row.Free - taken, open);
                open -= row.Free;
                rows[i] = row;
            }
        }

        /// <summary>The bus that can leave the stop first: one that stands there, one on the way down, one at the hill, one on the way up.</summary>
        private static int First(IReadOnlyList<Bus> buses)
        {
            foreach (At where in new[] { At.Stop, At.Down, At.Hill, At.Up })
                if (NextOf(buses, where, -1) is int i && i >= 0)
                    return i;
            return 0;
        }

        /// <summary>The buses at one place in the order in which they come to the stop. -1: no more.</summary>
        private static int NextOf(IReadOnlyList<Bus> buses, At where, int after)
        {
            int best = -1;
            for (int i = 0; i < buses.Count; i++)
                if (buses[i].Where == where && (after < 0 || Before(buses, after, i)) && (best < 0 || Before(buses, i, best)))
                    best = i;
            return best;
        }

        private static bool Before(IReadOnlyList<Bus> buses, int a, int b) =>
            buses[a].Rest < buses[b].Rest || (!(buses[a].Rest > buses[b].Rest) && a < b);

        private static bool Leaves(in Day day, in RideTimes times, double ready, out double leaves)
        {
            leaves = SkiBusRideRules.LatestLeave(day, times, ready);
            return leaves + times.Up(leaves) <= day.LastArrive + 0.001;
        }

        /// <summary>Tomorrow's buses after the first one, which leaves at <paramref name="first"/> (over 24). One without an hour waits for guests.</summary>
        private static void Tomorrow(List<BusTrip> into, in Day day, in RideTimes times, double first, int more, int seats)
        {
            double before = first - 24.0;
            for (int i = 0; i < more; i++)
            {
                bool runs = Leaves(day, times, System.Math.Max(day.FirstLeave, before + SkiBusRideRules.MinStand), out double leaves);
                into.Add(new BusTrip { State = runs ? BusTripState.Leaves : BusTripState.WithGuests, Hour = runs ? 24.0 + leaves : -1.0, Free = seats });
                before = runs ? leaves : before;
            }
        }

        private static BusTrip Away(in Bus bus, bool stuck) => new BusTrip
        {
            State = bus.Where == At.Up ? BusTripState.ToHill : bus.Where == At.Hill ? BusTripState.AtHill : bus.Where == At.Down ? BusTripState.ToTown : BusTripState.InTown,
            Hour = -1.0, Aboard = bus.Up + bus.Home, Stuck = stuck,
        };

        /// <summary>Where the buses are, for the picture: one entry per place that has one.</summary>
        public static void Places(List<BusSpot> into, IReadOnlyList<Bus> buses, IReadOnlyList<bool> stuck)
        {
            into.Clear();
            for (int i = 0; i < buses.Count; i++)
            {
                BusTripState at = Away(buses[i], false).State;
                int k = into.FindIndex(s => s.At == at);
                BusSpot spot = k >= 0 ? into[k] : new BusSpot { At = at };
                spot.Buses++;
                spot.Aboard += buses[i].Up + buses[i].Home;
                spot.Stuck |= stuck[i];
                if (k >= 0)
                    into[k] = spot;
                else
                    into.Add(spot);
            }
            into.Sort((a, b) => a.At.CompareTo(b.At));
        }
    }
}
