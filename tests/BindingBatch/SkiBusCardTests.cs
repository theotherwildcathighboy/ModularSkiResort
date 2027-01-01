// SkiBusCardTests: SkiBusCardRules, what the hub shows of a Ski Bus Stop (`busStops` and the building card's lines).
//   * Nothing known: no row. One field not known: that line goes, and no 0 stands in its place.
//   * The next bus today, tomorrow and due now; a last bus after midnight; every reason; people left behind.
//   * One shape on the wire, and every field of a row moves Equals.

using System;
using System.Collections.Generic;
using System.Reflection;
using SkiResortMod.Systems;
using Colossal.UI.Binding;
using Row = SkiResortMod.Systems.SkiBusCardRules.Row;

namespace BindingBatch
{
    internal static class SkiBusCardTests
    {
        private static readonly EntityRef Stop = new EntityRef(445, 1);

        private static void WriteEntity(IJsonWriter w, EntityRef e)
        {
            w.TypeBegin("Unity.Entities.Entity");
            w.PropertyName("index");
            w.Write(e.Index);
            w.PropertyName("version");
            w.Write(e.Version);
            w.TypeEnd();
        }

        private static SkiBusCard Bus() => new SkiBusCard
        {
            Known = true, Buses = 2, MaxBuses = 4, Seats = 80, BuyPrice = 45000, SellPrice = 22500, NextUpHour = 9.25, LastHomeHour = 18.0, OnBoard = 31, BroughtToday = 118,
            Trips = new[] { new BusTrip { State = BusTripState.Leaves, Hour = 9.25, Free = 49 } }, Spots = new[] { new BusSpot { At = BusTripState.InTown, Buses = 1, Aboard = 31 } },
            LeftToday = 0, StopMonthly = 2000, BusesMonthly = 6600, OneBusMonthly = 3300, KeptBuses = -1, RouteStops = 0, RideHours = 1.52, FreeSeats = 49, CarsToday = -1, FreeSpaces = -1, FromStops = -1,
            Choices = new List<BusChoice> { new BusChoice { Home = new EntityRef(446, 1), AddHours = 0.24, Can = BusJoin.Can }, new BusChoice { Home = new EntityRef(447, 1), AddHours = -1.0, Can = BusJoin.Unknown } },
        };

        private static Row Of(SkiBusCard card, double hour = 8.0, long money = 1000000, int month = 10) =>
            SkiBusCardRules.TryRow(Stop, card, hour, money, month, out Row row) ? row : throw new InvalidOperationException("no row");

        /// <summary>What a row says, each fact that is known as Name(numbers).</summary>
        private static string Lines(SkiBusCard card, double hour = 8.0, int month = 10)
        {
            Row r = Of(card, hour, month: month);
            var parts = new List<string>();
            void Add(bool known, string name, int a = 0, int b = 0)
            {
                if (known)
                    parts.Add(name + "(" + a + "," + b + ")");
            }
            Add(r.Why != BusWhyNot.None, "Why", (int)r.Why, r.OpenMonth);
            Add(r.Stuck > 0, "Stuck", r.Stuck, r.Buses);
            Add(r.SlowHome > 0, "SlowHome", r.SlowHome);
            Add(r.Buses >= 0, "Buses", r.Buses, r.MaxBuses);
            Add(!r.Home.IsNull, "Shared");
            Add(r.RouteStops > 0, "RouteStops", r.RouteStops);
            Add(r.NextMin >= 0 || r.NextDay == BusDay.WithGuests, r.DropOff ? "NextHome" : "Next", r.NextMin, (int)r.NextDay);
            Add(r.Free >= 0, "Free", r.Free);
            Add(r.LastMin >= 0, "LastHome", r.LastMin);
            Add(r.FromStops > 0, "FromStops", r.FromStops);
            Add(r.OnBoard >= 0, "OnBoard", r.OnBoard, r.AllSeats);
            Add(r.Brought >= 0, "Brought", r.Brought);
            Add(r.Cars >= 0, "Cars", r.Cars);
            Add(r.Spaces >= 0, "Spaces", r.Spaces);
            Add(r.Left > 0, "NoSeat", r.Left);
            Add(r.BusesMonthly >= 0, "Monthly", r.BusesMonthly);
            return string.Join(" ", parts);
        }

        internal static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "ski bus card";
            check(!SkiBusCardRules.TryRow(Stop, default, 8.0, 0, 10, out _) && !SkiBusCardRules.TryRow(Stop, SkiBusCard.Unknown, 8.0, 0, 10, out _), W, "nothing known: no row");
            SkiBusCard blank = SkiBusCard.Unknown;
            blank.Known = true;
            check(Lines(blank) == "", W, "a known stop without one known number: no line: " + Lines(blank));
            check(Lines(Bus()) == "Buses(2,4) Next(555,0) Free(49,0) LastHome(1080,0) OnBoard(31,160) Brought(118,0) Monthly(6600,0)", W, "two buses: " + Lines(Bus()));

            // a field that is not known takes its line and no other
            string all = Lines(Bus());
            foreach ((string field, string line) in new[] { ("Buses", "Buses"), ("NextUpHour", "Next"), ("LastHomeHour", "LastHome"), ("FreeSeats", "Free"), ("OnBoard", "OnBoard"), ("Seats", "OnBoard"),
                         ("BroughtToday", "Brought"), ("BusesMonthly", "Monthly") })
            {
                object boxed = Bus();
                FieldInfo f = typeof(SkiBusCard).GetField(field);
                f.SetValue(boxed, f.FieldType == typeof(double) ? (object)double.NaN : -1);
                string lines = Lines((SkiBusCard)boxed);
                check(all.Contains(line) && !lines.Contains(line), W, field + " not known: " + lines);
            }

            // the next bus
            SkiBusCard b = Bus();
            check(Of(b, 9.25).NextDay == BusDay.Now && Of(b, 9.5).NextDay == BusDay.Now && Of(b, 9.2).NextDay == BusDay.Today, W, "its time has come: it loads, or it is late");
            b.PowderRun = true;
            check(Of(b, 9.2).NextDay == BusDay.Powder && Of(b, 9.25).NextDay == BusDay.Now, W, "the early bus of a powder day");
            b = Bus();
            b.NextUpHour = 32.5;
            check(Of(b, 20.0).NextDay == BusDay.Tomorrow && Of(b, 20.0).NextMin == 510, W, "tomorrow at 08:30");
            b.LastHomeHour = 24.25;
            check(Of(b, 20.0).LastMin == 15, W, "a last bus after midnight");
            check(SkiBusBoard.MinuteOf(8.99) == 540 && SkiBusBoard.MinuteOf(23.99) == 0 && SkiBusBoard.MinuteOf(0.0) == 0 && SkiBusBoard.MinuteOf(-1.0) == -1 &&
                  SkiBusBoard.MinuteOf(double.PositiveInfinity) == -1, W, "times in steps of 5 minutes; midnight is known, -1 is not");

            b = Bus();
            b.NextUpHour = -1.0;
            b.OnDemand = true;
            check(Of(b, 9.2).NextDay == BusDay.WithGuests && Of(b, 9.2).NextMin == -1 && Lines(b).Contains(" Next(-1,4) ") && !Lines(b).Contains("Free"), W, "no run is planned, the bus leaves when guests come: " + Lines(b));
            b.Why = BusWhyNot.AreaClosed;
            check(!Lines(b).Contains("Next"), W, "a closed ski area has no next bus: " + Lines(b));

            // people left behind
            b = Bus();
            b.LeftToday = 57;
            check(Lines(b).Contains(" NoSeat(57,0) "), W, "57 people found no seat: " + Lines(b));

            // routes
            check(Of(Bus()).RideMin == 90 && Of(Bus()).Choices[0].AddMin == 15 && Of(Bus()).Choices[1].AddMin == -1 && Of(blank).Choices.Length == 0 && Of(blank).RideMin == -1, W, "the ride and what sharing adds, in steps of 5 minutes");
            b = Bus();
            b.Home = new EntityRef(446, 1);
            b.Buses = b.MaxBuses = b.OnBoard = -1;
            b.KeptBuses = 2;
            b.BusesMonthly = 0;
            check(Lines(b) == "Shared(0,0) Next(555,0) Free(49,0) LastHome(1080,0) Brought(118,0) Monthly(0,0)" && Of(b).Kept == 2 && !Of(b).CanBuy && !Of(b).CanSell, W, "it shares another stop's buses: " + Lines(b));
            b.KeptBuses = 1;
            check(Of(b).Kept == -1, W, "the first bus is no bought one: nothing to say");
            b = Bus();
            b.RouteStops = 2;
            check(Lines(b).Contains(" RouteStops(2,0) "), W, "two stops ride along: " + Lines(b));

            // park and ride at a station in town
            b = Bus();
            b.Station = true;
            b.CarsToday = 14;
            b.FreeSpaces = 36;
            check(Lines(b).Contains(" Brought(118,0) Cars(14,0) Spaces(36,0) "), W, "cars and spaces: " + Lines(b));

            // the rows of the board, one per bus
            b = Bus();
            b.HomeName = "12 Main Street";
            b.PowderRun = true;
            b.DayTrips = 2;
            b.Trips = new[]
            {
                new BusTrip { State = BusTripState.Leaves, Hour = 6.0, Free = 55 }, new BusTrip { State = BusTripState.Leaves, Hour = 7.77, Free = 80 },
                new BusTrip { State = BusTripState.ToHill, Hour = -1.0, Aboard = 31, Stuck = true }, new BusTrip { State = BusTripState.Leaves, Hour = 30.5, Free = 80 },
            };
            Row board = Of(b, 5.4);
            check(board.Trips.Length == 4 && board.Trips[0].Min == 360 && board.Trips[0].Day == BusDay.Powder && board.Trips[1].Min == 465 && board.Trips[1].Day == BusDay.Today &&
                  board.Trips[2].Min == -1 && board.Trips[2].Aboard == 31 && board.Trips[2].Stuck && board.Trips[3].Day == BusDay.Tomorrow && board.Trips[3].Min == 390 &&
                  board.NowMin == 320 && board.DayTrips == 2 && board.HomeName == "12 Main Street", W, "one row per bus: only the first is the early one of a powder day, and no hour is rounded up");
            check(Of(b, 6.0).Trips[0].Day == BusDay.Now, W, "the first bus is due");
            b.Why = BusWhyNot.AreaClosed;
            check(Of(b).Trips.Length == 0 && Of(b).DayTrips == -1, W, "a closed ski area has no board");

            // a drop-off at the hill: the buses home of the stops that end there, and no bus of its own
            var never = new[] { BusWhyNot.StopNoRoad, BusWhyNot.NoLodge, BusWhyNot.LodgeNoRoad, BusWhyNot.NoWay, BusWhyNot.TooLong, BusWhyNot.NoStop };
            foreach (BusWhyNot reason in System.Enum.GetValues(typeof(BusWhyNot)))
                check(SkiBusCardRules.CanRun(reason) == (System.Array.IndexOf(never, reason) < 0), W, $"the season goals and the stars: {reason}");

            SkiBusCard Hill(SkiBusBoard.Hill hill, BusWhyNot why = BusWhyNot.None, bool carries = true)
            {
                SkiBusCard card = SkiBusCard.Unknown;
                card.Known = true;
                card.StopMonthly = 6000;
                SkiBusCardRules.DropOff(ref card, hill, why, carries);
                return card;
            }
            var home = new SkiBusBoard.Hill { Stops = 3, Runs = true, LastBus = 18.0, Next = new SkiBusBoard.Next { Hour = 16.0 + 1.0 / 6.0, Seats = 42 } };
            b = Hill(home);
            check(Lines(b, 12.0) == "NextHome(970,0) Free(42,0) LastHome(1080,0) FromStops(3,0)", W, "a drop-off with a bus home: " + Lines(b, 12.0));
            Row at = Of(b, 12.0);
            check(at.DropOff && at.FromStops == 3 && at.Buses == -1 && at.BuyPrice == -1 && at.SellPrice == -1 && !at.CanBuy && !at.CanSell && at.OnBoard == -1 && at.Brought == -1 && at.Spaces == -1 && at.BusesMonthly == -1 && at.StopMonthly == 6000 &&
                  at.Choices.Length == 0, W, "no bus to buy or sell, no route, no parking, no bill of buses");
            check(Of(b, 16.2).NextDay == BusDay.Now, W, "the bus home is due");
            check(Lines(Hill(home, BusWhyNot.NoOpenTrail), 12.0) == Lines(b, 12.0), W, "the trails closed at noon: the bus home still leaves, so no reason says that none runs");
            check(Lines(Hill(home, BusWhyNot.AreaClosed), 12.0) == "Why(5,10) FromStops(3,0)", W, "a closed ski area keeps its reason: " + Lines(Hill(home, BusWhyNot.AreaClosed), 12.0));
            home.Next = new SkiBusBoard.Next { Hour = -1.0, Seats = 80 };
            check(Lines(Hill(home)) == "NextHome(-1,4) LastHome(1080,0) FromStops(3,0)", W, "no run home is planned: when guests come: " + Lines(Hill(home)));
            check(Lines(Hill(home, carries: false)) == "LastHome(1080,0) FromStops(3,0)", W, "the buses take nobody: no next bus: " + Lines(Hill(home, carries: false)));
            check(Lines(Hill(home, BusWhyNot.NoOpenTrail)) == "Why(6,-1) FromStops(3,0)", W, "no trail is open and nobody waits: " + Lines(Hill(home, BusWhyNot.NoOpenTrail)));
            home.Runs = false;
            home.LastBus = -1.0;
            check(Lines(Hill(home)) == "FromStops(3,0)", W, "the hours of the stops are not known yet: " + Lines(Hill(home)));
            check(Lines(Hill(SkiBusBoard.Hill.None)) == "Why(8,-1)" && Of(Hill(SkiBusBoard.Hill.None)).FromStops == -1, W, "no stop sends a bus: " + Lines(Hill(SkiBusBoard.Hill.None)));
            check(Hill(SkiBusBoard.Hill.None, BusWhyNot.AreaClosed).Why == BusWhyNot.AreaClosed, W, "no stop, and the ski area is closed: the season comes first");

            // next to the next bus home, a last one that is over before it contradicts it
            home = new SkiBusBoard.Hill { Stops = 1, Runs = true, LastBus = 23.0, Next = new SkiBusBoard.Next { Hour = 25.5, Seats = 62 } };
            check(Lines(Hill(home), 22.8) == "NextHome(90,1) Free(62,0) FromStops(1,0)" && Of(Hill(home), 22.8).LastMin == -1, W, "the next bus home leaves after the planned last one: " + Lines(Hill(home), 22.8));
            home.Next.Hour = 23.0;
            check(Lines(Hill(home), 22.8).Contains(" LastHome(1380,0) "), W, "the next bus home is the last one: " + Lines(Hill(home), 22.8));
            home.Next.Hour = -1.0;
            check(Lines(Hill(home), 22.8).Contains(" LastHome(1380,0) "), W, "no run home is planned: the last hour stays: " + Lines(Hill(home), 22.8));

            // a traffic jam: the bus is late, or it has cost the day's first run
            b = Bus();
            b.StuckBuses = 1;
            check(Lines(b).StartsWith("Stuck(1,2) Buses(2,4) Next(555,0) ") && Of(b).Stuck == 1, W, "one of two buses is in a jam: " + Lines(b));
            b.SlowHomeHours = 11;
            check(Of(b).SlowHome == -1 && !Lines(b).Contains("SlowHome"), W, "the jam of now is the cause of a slow ride home: one line");
            b.StuckBuses = 0;
            check(Lines(b).StartsWith("SlowHome(11,0) Buses(2,4) ") && Of(b).SlowHome == 11, W, "a ride home of 11 h: " + Lines(b));
            b.StuckBuses = 1;
            b.Why = BusWhyNot.Traffic;
            b.NextUpHour = 24.0 + 7.0 + 50.0 / 60.0;
            b.OnBoard = b.BroughtToday = 0;
            b.DayTrips = b.Buses = 1;
            check(Lines(b, 11.0) == "Why(9,-1) Buses(1,4) Next(470,1) Free(49,0) Monthly(6600,0)", W, "no run today, and tomorrow's still shows: " + Lines(b, 11.0));
            b.BroughtToday = 40;
            check(Lines(b, 11.0).Contains(" LastHome(1080,0) "), W, "people are up: they need the last bus home: " + Lines(b, 11.0));
            b.Why = BusWhyNot.AreaClosed;
            check(!Lines(b).Contains("Stuck") && !Lines(b).Contains("SlowHome") && Of(b).Stuck == -1 && Of(b).SlowHome == -1, W, "one reason is enough: " + Lines(b));

            // the row of the Problems list: a day without a bus, or all buses stuck. Not for a part of them, and only at the stop that owns them
            int HeldUp(BusWhyNot why, int stuck, int buses, int home = 0, bool known = true) =>
                SkiBusCardRules.HeldUp(new SkiBusCard { Known = known, Why = why, StuckBuses = stuck, Buses = buses, Home = home == 0 ? default : new EntityRef(home, 1) });
            check(HeldUp(BusWhyNot.Traffic, 0, 3) == 0 && HeldUp(BusWhyNot.Traffic, 3, 3) == 0 && HeldUp(BusWhyNot.None, 1, 1) == 1 && HeldUp(BusWhyNot.None, 3, 3) == 3, W, "the Problems list names the jam");
            check(HeldUp(BusWhyNot.None, 1, 3) == -1 && HeldUp(BusWhyNot.None, 0, 0) == -1 && HeldUp(BusWhyNot.AreaClosed, 2, 2) == -1 &&
                  HeldUp(BusWhyNot.Traffic, 1, 1, 7) == -1 && HeldUp(BusWhyNot.Traffic, 1, 1, 0, false) == -1, W, "no row in the Problems list: 1 of 3 stuck, another reason, a stop that shares buses");

            // money
            b = Bus();
            b.Buses = 4;
            check(Of(Bus(), money: 45000).CanBuy && !Of(Bus(), money: 44999).CanBuy && Of(Bus()).CanSell && !Of(b).CanBuy, W, "the price in the city's money, and room at the stop");
            b.Buses = 1;
            check(!Of(b).CanSell, W, "the last bus stays");
            b = Bus();
            b.BuyPrice = b.SellPrice = -1;
            check(!Of(b).CanBuy && !Of(b).CanSell && Of(b).BuyPrice == -1, W, "no price: no button");

            // the reasons
            foreach (BusWhyNot why in Enum.GetValues(typeof(BusWhyNot)))
            {
                if (why == BusWhyNot.None || why == BusWhyNot.Traffic)
                    continue;
                b = Bus();
                b.Why = why;
                b.OnBoard = b.BroughtToday = 0;
                int month = why == BusWhyNot.AreaClosed ? 10 : -1;
                check(Lines(b) == "Why(" + (int)why + "," + month + ") Buses(2,4) Monthly(6600,0)", W, why + ": the reason in place of times and people: " + Lines(b));
            }
            b = Bus();
            b.Why = BusWhyNot.AreaClosed;
            check(Of(b, month: -1).OpenMonth == -1 && Of(b, month: 12).OpenMonth == -1, W, "a month that is not known");
            b.Why = BusWhyNot.NoOpenTrail;
            check(!Lines(b).Contains("Next") && Lines(b).Contains("LastHome(1080") && Lines(b).Contains("Brought(118"), W, "the trails closed at noon: the people on the hill still get home: " + Lines(b));

            check(OperationsPrices.BusBuy == OperationsPrices.GroomerBuy && OperationsPrices.BusSell == 22500, W, "one more bus costs what a groomer costs, and half of it comes back");

            // one shape, every field
            var slot = new HubWriterSlot();
            var shapes = new Dictionary<string, ulong>();
            bool ok = slot.Write(new WireWriter(), w => SkiBusCardRules.Write(w, new[] { Of(Bus()), Of(blank), Of(b) }, WriteEntity), shapes, out string problem, out _);
            check(ok && problem == null && shapes.Count == 5, W, "one shape for every stop, its choices, its rows and its places (" + problem + ")");
            ok = slot.Write(new WireWriter(), w => SkiBusCardRules.Write(w, new Row[0], WriteEntity), shapes, out problem, out _);
            check(ok && problem == null, W, "no stop passes (" + problem + ")");
            var wire = new WireWriter();
            SkiBusCardRules.Write(wire, new[] { Of(Bus()) }, WriteEntity);
            string text = wire.Wire.ToString();
            foreach (FieldInfo f in typeof(Row).GetFields())
            {
                object boxed = Of(Bus());
                object v = f.GetValue(boxed);
                f.SetValue(boxed, v is int i ? i + 1 : v is bool t ? !t : v is BusDay ? BusDay.Now : v is BusWhyNot ? BusWhyNot.TooLong : v is SkiBusCardRules.Choice[] ? new SkiBusCardRules.Choice[1] : v is SkiBusCardRules.Trip[] ? new SkiBusCardRules.Trip[1] : v is BusSpot[] ? new BusSpot[1] : v is string ? "x" : (object)new EntityRef(9, 9));
                check(!Of(Bus()).Equals((Row)boxed), W, "Equals does not see " + f.Name);
                check(text.Contains("." + char.ToLowerInvariant(f.Name[0]) + f.Name.Substring(1)), W, "not on the wire: " + f.Name);
            }
            foreach (FieldInfo f in typeof(SkiBusCardRules.Choice).GetFields())
            {
                Row other = Of(Bus());
                object choice = other.Choices[0], v = f.GetValue(choice);
                f.SetValue(choice, v is int i ? i + 1 : v is BusJoin ? BusJoin.Full : v is string ? "x" : (object)new EntityRef(9, 9));
                other.Choices[0] = (SkiBusCardRules.Choice)choice;
                check(!Of(Bus()).Equals(other) && text.Contains("." + char.ToLowerInvariant(f.Name[0]) + f.Name.Substring(1)), W, "a choice: " + f.Name);
            }
            check(Of(Bus()).Equals(Of(Bus())), W, "the same stop");
        }
    }
}
