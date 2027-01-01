// The rows of a stop's departure board in the hub (SkiBusTripRules): one per bus, in the order in which they leave.
//   bus trips    by hand: a morning, buses away, a jam, the evening, no plan; then every mix of up to four buses at every hour

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using At = SkiResortMod.Systems.SkiBusPlanRules.At;
using Fleet = SkiResortMod.Systems.SkiBusFleetRules;
using Plan = SkiResortMod.Systems.SkiBusPlanRules;
using Bus = SkiResortMod.Systems.SkiBusFleetRules.Bus;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using Trips = SkiResortMod.Systems.SkiBusTripRules;

namespace ResortBatch
{
    public static class SkiBusTripTests
    {
        private const string W = "bus trips";

        private static Bus B(At where, int up = 0, int home = 0, double rest = 0.0) => new Bus { Where = where, Able = true, Up = up, Home = home, Rest = rest };

        private static List<BusTrip> Fill(double hour, double next, int free, int loader, int jam, params Bus[] buses) => Booked(hour, next, free, loader, jam, 0, int.MaxValue, buses);

        private static List<BusTrip> Booked(double hour, double next, int free, int loader, int jam, int booked, int room, params Bus[] buses) => Offered(hour, next, free, loader, jam, booked, room, -1, buses);

        private static List<BusTrip> Offered(double hour, double next, int free, int loader, int jam, int booked, int room, int offered, params Bus[] buses)
        {
            Rides.RideTimes t = Rides.FromRoad(1.5 * Rides.DriveSecondsPerHour);
            Rides.Day day = Rides.DayOf(true, 9.0, 21.0, t, true);
            var into = new List<BusTrip>();
            Trips.Fill(into, day, t, hour, new SkiBusBoard.Next { Hour = next, Seats = free }, buses, buses.Select((_, i) => i == jam).ToArray(), loader, 80, booked, room, offered);
            return into;
        }

        private static string Text(List<BusTrip> trips) => string.Join(", ", trips.Select(x => x.State == BusTripState.Leaves
            ? FormattableString.Invariant($"{x.Hour:0.00} {x.Free}") + (x.Stuck ? " jam" : "") : x.State + (x.Aboard > 0 ? " " + x.Aboard : "") + (x.Stuck ? " jam" : "")));

        public static void Run(Func<bool, string, string, bool> check)
        {
            string s = Text(Fill(6.5, 7.0, 55, 0, -1, B(At.Stop, 25)));
            check(s == "7.00 55", W, "one bus: " + s);
            s = Text(Fill(6.5, 7.0, 55, 1, -1, B(At.Stop), B(At.Stop, 25)));
            check(s == "7.00 55, 8.75 80", W, "the second bus starts its stand when the first has left: " + s);
            s = Text(Booked(5.25, 7.0, 0, 0, -1, 144, int.MaxValue, B(At.Stop, 10), B(At.Stop)));
            check(s == "7.00 0, 8.75 6", W, "154 people have a seat, 10 of them are aboard: 74 go with the second bus: " + s);
            s = Text(Booked(5.25, 7.0, 0, 0, -1, 144, 0, B(At.Stop, 10), B(At.Stop)));
            check(s == "7.00 0, 8.75 0", W, "the same, and the last 6 seats are needed for guests who are at the hill already: " + s);
            s = Text(Booked(5.25, 7.0, 0, 0, -1, 144, 86, B(At.Stop, 10), B(At.Stop), B(At.Up, 9)));
            check(s == "7.00 0, 8.75 6, ToHill 9", W, "the seats of a bus that is away are not in the row of another one: " + s);
            s = Text(Booked(5.25, 7.0, 30, 0, -1, 40, int.MaxValue, B(At.Stop, 10), B(At.Stop)));
            check(s == "7.00 30, 8.75 80", W, "the first bus has room: nobody is booked on the second: " + s);
            s = Text(Offered(5.0, 8.75, 70, -1, -1, 90, int.MaxValue, 1, B(At.Down, 0, 0, 0.5), B(At.Down, 0, 0, 1.5)));
            check(s == "8.50 0, 8.75 70", W, "both buses are on the way down and 90 people have a seat: the nearest bus is full, the board names the second one: " + s);
            s = Text(Offered(5.0, 7.0, 70, -1, -1, 90, int.MaxValue, 1, B(At.Down, 0, 0, 0.5), B(At.Down, 0, 0, 1.5), B(At.Down, 0, 0, 2.5)));
            check(s == "7.00 0, 7.00 70, 9.25 80", W, "the full bus is never after the one that the board names, and a third one has all its seats: " + s);
            s = Text(Offered(5.0, 8.75, 70, -1, 0, 90, int.MaxValue, 1, B(At.Down, 0, 3, 0.5), B(At.Down, 0, 0, 1.5)));
            check(s == "8.75 70, ToTown 3 jam", W, "the nearest bus is in a jam, so it comes after the run that the board names: " + s);
            SkiBusFleetRules.Bus broken = B(At.Down, 0, 3, 0.5);
            broken.Able = false;
            s = Text(Offered(5.0, 8.75, 70, -1, -1, 90, int.MaxValue, 1, broken, B(At.Down, 0, 0, 1.5)));
            check(s == "8.75 70, ToTown 3", W, "the nearest bus cannot drive: " + s);
            s = Text(Fill(9.0, 9.5, 80, 2, -1, B(At.Up, 31), B(At.Hill), B(At.Stop)));
            check(s == "9.50 80, ToHill 31, AtHill", W, "two are away, and the board tells where: " + s);
            s = Text(Fill(9.0, 9.5, 80, 0, -1, B(At.Stop), B(At.Down, 0, 12, 1.0)));
            check(s == "9.50 80, 11.00 80", W, "one that comes down leaves after its rest and its stand: " + s);
            s = Text(Fill(9.0, 9.5, 80, 0, 1, B(At.Stop), B(At.Down, 0, 12, 1.0)));
            check(s == "9.50 80, ToTown 12 jam", W, "in a jam nobody knows its hour: " + s);
            s = Text(Fill(10.0, 11.5, 80, -1, 0, B(At.Down, 0, 12, 1.0)));
            check(s == "11.50 80 jam", W, "the only bus is the one that is late: " + s);
            s = Text(Fill(12.0, -1.0, 80, 0, -1, B(At.Stop), B(At.Up, 3)));
            check(s == "WithGuests, ToHill 3", W, "no hour is planned: " + s);
            List<BusTrip> evening = Fill(22.0, 31.0, 80, 0, -1, B(At.Stop), B(At.Stop), B(At.Hill));
            check(evening.Count == 3 && evening.All(x => x.State == BusTripState.Leaves && x.Hour >= 31.0) && evening[1].Hour > 31.25 && evening[2].Hour > evening[1].Hour, W, "all of tomorrow's buses: " + Text(evening));
            check(Trips0(false).Count == 0 && Trips0(true).Count == 0, W, "a closed day and a stop without a bus have no rows");

            var spots = new List<BusSpot>();
            Trips.Places(spots, new[] { B(At.Hill, 0, 4), B(At.Up, 31), B(At.Up, 9), B(At.Stop, 2) }, new[] { false, false, true, false });
            check(spots.Count == 3 && spots[0].At == BusTripState.InTown && spots[0].Aboard == 2 && spots[1].At == BusTripState.ToHill && spots[1].Buses == 2 && spots[1].Aboard == 40 && spots[1].Stuck &&
                  spots[2].At == BusTripState.AtHill && spots[2].Aboard == 4 && !spots[2].Stuck, W, "the picture: a bus in town, two on the way up, one at the hill");

            // every mix of buses at every half hour: one row per bus, the hours in order, none before now
            Rides.RideTimes t = Rides.FromRoad(1.5 * Rides.DriveSecondsPerHour);
            Rides.Day day = Rides.DayOf(true, 9.0, 21.0, t, true);
            var all = new[] { At.Stop, At.Up, At.Hill, At.Down };
            string wrong = "";
            for (int n = 1; n <= 4; n++)
                for (int mix = 0; mix < 1 << 2 * n; mix++)
                    for (double hour = 0.0; hour < 24.0; hour += 0.5)
                        for (int plan = 0; plan < 3; plan++)
                        {
                            Bus[] buses = Enumerable.Range(0, n).Select(i => B(all[mix >> 2 * i & 3], i, i, i * 0.7)).ToArray();
                            double next = plan == 0 ? -1.0 : plan == 1 ? hour + 0.25 : 31.0;
                            List<BusTrip> rows = Fill(hour, next, 60, Array.FindIndex(buses, x => x.Where == At.Stop), -1, buses);
                            double last = 0.0;
                            bool ok = rows.Count == n;
                            foreach (BusTrip row in rows)
                                if (row.State == BusTripState.Leaves)
                                {
                                    ok &= row.Hour >= last && row.Hour >= hour && (row.Hour >= 24.0 || row.Hour + t.Up(row.Hour) <= day.LastArrive + 0.01 || row.Hour == next);
                                    last = row.Hour;
                                }
                            if (!ok && wrong == "")
                                wrong = $"{n} buses, mix {mix}, {hour} h, plan {plan}: {Text(rows)}";
                        }
            check(wrong == "", W, "any fleet at any hour: " + wrong);
            Seats(check, day, t);
        }

        /// <summary>As SkiCoachSystem does it: the offer, the board, the rows. All rows together have no more free seats than there are people who would still be told a run.</summary>
        private static void Seats(Func<bool, string, string, bool> check, Rides.Day day, Rides.RideTimes t)
        {
            var random = new Random(31);
            string wrong = "";
            int rides = 0, full = 0, held = 0;
            for (int n = 0; n < 200000; n++)
            {
                double hour = random.Next(0, 56) * 0.25;
                var buses = new List<Bus>();
                int owned = random.Next(1, 5);
                for (int i = random.Next(0, 4) == 0 ? 1 : 0; i < owned; i++)
                {
                    Bus b = B((At)new[] { (int)At.Stop, (int)At.Down, (int)At.Up, (int)At.Hill }[random.Next(0, 4)]);
                    b.Stood = random.Next(0, 9) * 0.25;
                    b.Rest = b.Where == At.Down ? random.Next(0, 17) * 0.25 : 0.0;
                    if (b.Where == At.Stop && !buses.Exists(x => x.Loads))
                    {
                        b.Loads = true;
                        b.Up = random.Next(0, 81);
                    }
                    buses.Add(b);
                }
                int loader = buses.FindIndex(b => b.Loads);
                var people = new Rides.People { Seats = 80, Waiting = random.Next(0, 3) * random.Next(0, 30), Coming = random.Next(0, 3) * random.Next(0, 90) };
                int room = random.Next(0, 3) == 0 ? random.Next(-20, 90) : owned * 80 - people.Waiting - people.Coming;
                Fleet.Lead lead = Fleet.LeadOf(people, buses, owned, loader, room, random.Next(0, 2) == 0);
                Plan.Offer Of(int bus, At at, int seats) => Plan.OfferOf(day, t, hour, at, bus < 0 ? hour : hour - buses[bus].Stood, bus < 0 ? 0.0 : buses[bus].Rest, 0.0, seats);
                Plan.Offer offer = Of(lead.Bus, lead.Where, lead.Seats), loads = loader < 0 ? default : Of(loader, At.Stop, 80 - buses[loader].Up - people.Waiting - people.Coming);
                SkiBusBoard.Kept kept = default;
                SkiBusBoard.Next next = Fleet.NextUp(day, t, hour, random.Next(0, 2) == 0, people, buses, loader, loader + 1, lead.Bus, ref offer, ref loads, ref kept, room);
                while (buses.Count < owned)
                    buses.Add(B(At.Hill));
                var rows = new List<BusTrip>();
                Trips.Fill(rows, day, t, hour, next, buses, new bool[owned], loader, 80, people.Waiting + people.Coming, room, lead.Where == At.Down ? lead.Bus : -1);
                int shown = rows.Where((x, i) => x.State == BusTripState.Leaves && x.Hour < 24.0 || i == 0 && x.State == BusTripState.WithGuests).Sum(x => x.Free), real = Math.Max(0, lead.Seats) + lead.MoreSeats;
                rides += shown > 0 ? 1 : 0;
                full += rows.Count > 1 && rows[0].Free == 0 && rows[1].State == BusTripState.Leaves && rows[1].Free > 0 && rows[1].Hour < 24.0 ? 1 : 0;
                held += loader >= 0 && room > 0 && next.Seats == room ? 1 : 0;
                if ((shown > real || rows.Count != owned || rows.Any(x => x.Free < 0)) && wrong == "")
                    wrong = FormattableString.Invariant($"at {hour}: {shown} shown, {real} real, room {room}, {people.Waiting + people.Coming} booked, lead {lead.Where} {lead.Bus}, loader {loader}: ") +
                            string.Join("; ", buses.Select(b => $"{b.Where} {b.Up} {b.Rest}")) + " -> " + Text(rows);
            }
            check(wrong == "", W, "all rows together show no more free seats than people get: " + wrong);
            check(rides > 20000 && full > 500 && held > 500, W, $"that was tested with free seats ({rides}), a full bus before the next one ({full}) and seats held for the evening ({held})");
        }

        private static List<BusTrip> Trips0(bool open)
        {
            Rides.RideTimes t = Rides.FromRoad(1.5 * Rides.DriveSecondsPerHour);
            var into = new List<BusTrip> { new BusTrip() };
            Trips.Fill(into, Rides.DayOf(open, 9.0, 21.0, t, true), t, 8.0, new SkiBusBoard.Next { Hour = 9.0 }, open ? Array.Empty<Bus>() : new[] { B(At.Stop) }, new[] { false }, -1, 80);
            return into;
        }
    }
}
