// SkiBusCardData: what the hub shows of one Ski Bus Stop, on its building card (`buildingCard`) and in its row of the Buildings view
// (`busStops`, bindings.ts BusStopRow). The bus system fills one SkiBusCard per stop (SkiBusDesk) and the rules below pick what shows.
// A number that is not known is below 0 and takes its row away: the hub never shows a 0 or a time for it. A bus system that gives no card
// (SkiBusCard.Known false, or no desk) leaves the stop as it is without these rows.
// Pure on purpose (IJsonWriter and System only): tests/BindingBatch SkiBusCardTests.

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts BUS_WHY_NOT: why no bus drives to the hill today. The first that is true is the one to give. APPEND ONLY.</summary>
    public enum BusWhyNot : byte
    {
        None = 0,          // buses run, or the last bus of today has left
        StopNoRoad = 1,
        NoLodge = 2,       // the ski area has no lodge that the bus can go to
        LodgeNoRoad = 3,   // the hill lodge has no road
        NoWay = 4,         // both have a road, and no road leads from one to the other
        AreaClosed = 5,    // the ski area is out of season
        NoOpenTrail = 6,   // in season, and no trail is open today
        TooLong = 7,       // the ride takes so long that no ski day is left
        NoStop = 8,        // a drop-off: no stop sends its buses there
        Traffic = 9,       // the bus did not come back in time for the first run of today. Tomorrow's still shows
    }

    /// <summary>bindings.ts BUS_JOIN: may this stop share the buses of another one? APPEND ONLY.</summary>
    public enum BusJoin : byte
    {
        Can = 0,
        Unknown = 1,   // the roads are still measured
        Full = 2,      // that bus calls at as many stops as it can
        NoDay = 3,     // the longer ride leaves no time to ski, or no road leads there
    }

    /// <summary>Another stop whose buses could serve this one. AddHours: what that adds to the ride from there, below 0 = not known.</summary>
    public struct BusChoice
    {
        public EntityRef Home;
        public double AddHours;
        public BusJoin Can;
    }

    /// <summary>One Ski Bus Stop as the bus system knows it. Start from <see cref="Unknown"/>, set <see cref="Known"/> and what is known.</summary>
    public struct SkiBusCard
    {
        /// <summary>False: the bus system has nothing to say about this stop yet. No row of the hub shows.</summary>
        public bool Known;
        public int Buses, MaxBuses;
        /// <summary>The seats of ONE bus.</summary>
        public int Seats;
        /// <summary>Money for one more bus, and what a sold one brings back.</summary>
        public int BuyPrice, SellPrice;
        /// <summary>The hour by which the next bus leaves the stop for the hill, as on the board of a station, and when the last bus of the day leaves the hill lodge. Hours on the clock,
        /// counted from the midnight that today began with: 8.5 = today 08:30, 32.5 = tomorrow 08:30, 24.25 = 00:15 in the coming night.</summary>
        public double NextUpHour, LastHomeHour;
        /// <summary>The trips to the hill that one of its buses can make in a day.</summary>
        public int DayTrips;
        /// <summary>Seats on the next bus that nobody has yet, also not somebody on the way to the stop.</summary>
        public int FreeSeats;
        /// <summary>No run to the hill is planned: a bus leaves when guests come. NextUpHour is below 0.</summary>
        public bool OnDemand;
        /// <summary>The next bus is the early one of a powder day.</summary>
        public bool PowderRun;
        /// <summary>People on this stop's buses now, both ways together.</summary>
        public int OnBoard;
        /// <summary>Since midnight: people its buses took to the hill, and people who wanted to go and found no seat all day.</summary>
        public int BroughtToday, LeftToday;
        /// <summary>A Ski Bus Station in town: those of BroughtToday who drove to it, and the free parking spaces near it.</summary>
        public int CarsToday, FreeSpaces;
        public bool Station;
        /// <summary>A Ski Bus Station beside a lodge at the hill. It owns no buses: NextUpHour, FreeSeats, OnDemand and LastHomeHour are about the buses home, as on its board.
        /// FromStops: the stops that send their buses there.</summary>
        public bool DropOff;
        public int FromStops;
        /// <summary>Money a month: the building's upkeep, all its buses together, and one bus.</summary>
        public int StopMonthly, BusesMonthly, OneBusMonthly;
        public BusWhyNot Why;
        /// <summary>Of its buses, those that are on the road much longer than the ride takes as a rule (SkiBusRideRules.IsStuck).</summary>
        public int StuckBuses;
        /// <summary>The hours of the ride home when it is so long that few people come (SkiBusPlanRules.SlowHome), below 1 = it is not.</summary>
        public int SlowHomeHours;
        /// <summary>The stop whose buses serve this one, default = its own. Then Buses is not known, and KeptBuses are those it owns and does not use.</summary>
        public EntityRef Home;
        public int KeptBuses;
        /// <summary>Other stops that ride along with the buses of this one.</summary>
        public int RouteStops;
        /// <summary>The ride to the hill in the morning.</summary>
        public double RideHours;
        /// <summary>The other stops with their own buses in the ski area. Null: this one cannot choose.</summary>
        public List<BusChoice> Choices;

        /// <summary>Nothing known: every number is below 0.</summary>
        public static SkiBusCard Unknown => new SkiBusCard
        {
            Buses = -1, MaxBuses = -1, Seats = -1, BuyPrice = -1, SellPrice = -1, NextUpHour = -1.0, LastHomeHour = -1.0, OnBoard = -1, BroughtToday = -1,
            LeftToday = -1, StopMonthly = -1, BusesMonthly = -1, OneBusMonthly = -1,
            KeptBuses = -1, RouteStops = -1, RideHours = -1.0, FreeSeats = -1, CarsToday = -1, FreeSpaces = -1, DayTrips = -1, FromStops = -1,
        };
    }

    /// <summary>bindings.ts BUS_DAY: how the time of the next bus reads. APPEND ONLY.</summary>
    public enum BusDay : byte { Today = 0, Tomorrow = 1, Now = 2, Powder = 3, WithGuests = 4 }

    public static class SkiBusCardRules
    {
        /// <summary>The bus runs in the season: no reason, or one that passes by itself. A stop with another one has never brought anybody.</summary>
        public static bool CanRun(BusWhyNot why) =>
            why != BusWhyNot.StopNoRoad && why != BusWhyNot.NoLodge && why != BusWhyNot.LodgeNoRoad && why != BusWhyNot.NoWay && why != BusWhyNot.TooLong && why != BusWhyNot.NoStop;

        /// <summary>One stop as the hub shows it: only what is known and says something now. A number below 0 = no row.</summary>
        public struct Row : IEquatable<Row>
        {
            public EntityRef Stop;
            public int Buses, MaxBuses, Seats, BuyPrice, SellPrice;
            /// <summary>The city can pay one more bus, and the stop has room for it. The stop can give one away.</summary>
            public bool CanBuy, CanSell;
            /// <summary>Minutes since midnight.</summary>
            public int NextMin, LastMin;
            public BusDay NextDay;
            /// <summary>People on the buses, and the seats of all buses.</summary>
            public int OnBoard, AllSeats;
            public int Brought, Left, StopMonthly, BusesMonthly, OneBusMonthly;
            public BusWhyNot Why;
            /// <summary>Buses in a traffic jam, above 0.</summary>
            public int Stuck;
            /// <summary>The ride home takes so many hours that few people come. Not next to Why or Stuck: one cause, one line.</summary>
            public int SlowHome;
            /// <summary>AreaClosed: the month (0..11) the ski area opens in, -1 = not known.</summary>
            public int OpenMonth;
            /// <summary>The stop whose buses serve it, default = its own.</summary>
            public EntityRef Home;
            /// <summary>The buses it owns and does not use, the stops that ride along with it, and the ride to the hill in minutes.</summary>
            public int Kept, RouteStops, RideMin;
            /// <summary>Seats that nobody has yet on the next bus.</summary>
            public int Free;
            /// <summary>Of Brought: by car to the station. The free parking spaces near it.</summary>
            public int Cars, Spaces;
            public bool Station;
            /// <summary>At the hill: Next, Free and Last are about the buses home. FromStops: the stops that send their buses there, above 0.</summary>
            public bool DropOff;
            public int FromStops;
            /// <summary>Its only bus is away with the first trip for the whole day. For the card's line only, not sent.</summary>
            public bool OneTrip;
            /// <summary>Never null.</summary>
            public Choice[] Choices;

            public bool Equals(Row o) =>
                Stop.Equals(o.Stop) && Buses == o.Buses && MaxBuses == o.MaxBuses && Seats == o.Seats && BuyPrice == o.BuyPrice && SellPrice == o.SellPrice &&
                CanBuy == o.CanBuy && CanSell == o.CanSell && NextMin == o.NextMin && LastMin == o.LastMin && NextDay == o.NextDay && OnBoard == o.OnBoard &&
                AllSeats == o.AllSeats && Brought == o.Brought && Left == o.Left && StopMonthly == o.StopMonthly && BusesMonthly == o.BusesMonthly &&
                OneBusMonthly == o.OneBusMonthly && Why == o.Why && Stuck == o.Stuck && SlowHome == o.SlowHome && OpenMonth == o.OpenMonth &&
                Home.Equals(o.Home) && Kept == o.Kept && RouteStops == o.RouteStops && RideMin == o.RideMin && Free == o.Free &&
                Cars == o.Cars && Spaces == o.Spaces && Station == o.Station && DropOff == o.DropOff && FromStops == o.FromStops && OneTrip == o.OneTrip && Same(Choices, o.Choices);
            public override bool Equals(object obj) => obj is Row o && Equals(o);
            public override int GetHashCode() => Stop.GetHashCode();

            private static bool Same(Choice[] a, Choice[] b)
            {
                bool same = a.Length == b.Length;
                for (int i = 0; same && i < a.Length; i++)
                    same = a[i].Home.Equals(b[i].Home) && a[i].AddMin == b[i].AddMin && a[i].Can == b[i].Can;
                return same;
            }
        }

        /// <summary>A BusChoice as it shows. AddMin -1 = not known.</summary>
        public struct Choice
        {
            public EntityRef Home;
            public int AddMin;
            public BusJoin Can;
        }

        /// <summary>The card of a drop-off. <paramref name="why"/>: the reason that its ski area gives. While a bus home is planned, no reason says that no bus runs, except that of a
        /// closed ski area. <paramref name="carries"/>: the buses take people at all.</summary>
        public static void DropOff(ref SkiBusCard card, in SkiBusBoard.Hill hill, BusWhyNot why, bool carries)
        {
            bool planned = hill.Next.Hour >= 0.0;
            card.DropOff = true;
            card.FromStops = hill.Stops;
            card.NextUpHour = hill.Next.Hour;
            card.FreeSeats = hill.Next.Seats;
            card.OnDemand = !planned && hill.Runs && carries;
            card.LastHomeHour = hill.LastBus;
            card.Why = planned ? why == BusWhyNot.NoOpenTrail ? BusWhyNot.None : why : why == BusWhyNot.None && hill.Stops == 0 ? BusWhyNot.NoStop : why;
        }

        /// <summary>Does a traffic jam hold up this stop, for the hub's Problems list? -1: no. 0: no bus runs today. Else all its buses are stuck, and this is
        /// their number. A stop that shares the buses of another one is not asked: that one has the row.</summary>
        public static int HeldUp(in SkiBusCard card) =>
            !card.Known || card.DropOff || !card.Home.IsNull ? -1
            : card.Why == BusWhyNot.Traffic ? 0
            : card.Why == BusWhyNot.None && card.Buses > 0 && card.StuckBuses >= card.Buses ? card.Buses : -1;

        /// <summary>What shows of a stop that is switched on. False: nothing is known.
        /// - With a reason no next bus shows. The last bus home, the people aboard and the people brought stay while the day had riders (the trails can
        ///   close at noon). A run that a traffic jam has cost today leaves tomorrow's on the card.
        /// - At a drop-off the last bus home shows only while the next one leaves by then: later, a line with an hour that is over would contradict it.
        /// - A bus whose time has come reads Now: it loads at the stop, or it is late.</summary>
        public static bool TryRow(EntityRef stop, in SkiBusCard card, double hour, long money, int openMonth, out Row row)
        {
            row = default;
            if (!card.Known)
                return false;
            bool rides = card.Why == BusWhyNot.None, runs = rides || card.Why == BusWhyNot.Traffic, riders = card.OnBoard > 0 || card.BroughtToday > 0, day = rides || riders;
            bool isLast = !card.DropOff || !(card.NextUpHour > card.LastHomeHour);
            bool buses = card.Buses > 0 && card.MaxBuses > 0;
            row = new Row
            {
                Stop = stop,
                Buses = buses ? card.Buses : -1,
                MaxBuses = buses ? Math.Max(card.Buses, card.MaxBuses) : -1,
                Seats = card.Seats > 0 ? card.Seats : -1,
                BuyPrice = Shown(card.BuyPrice),
                SellPrice = Shown(card.SellPrice),
                CanBuy = buses && card.Buses < card.MaxBuses && card.BuyPrice >= 0 && (card.BuyPrice == 0 || money >= card.BuyPrice),
                CanSell = buses && card.Buses > 1 && card.SellPrice >= 0,
                NextMin = runs ? SkiBusBoard.MinuteOf(card.NextUpHour) : -1,
                LastMin = day && isLast ? SkiBusBoard.MinuteOf(card.LastHomeHour) : -1,
                OnBoard = day && buses && card.Seats > 0 ? Shown(card.OnBoard) : -1,
                Brought = day ? Shown(card.BroughtToday) : -1,
                Cars = day ? Shown(card.CarsToday) : -1,
                Spaces = Shown(card.FreeSpaces),
                Station = card.Station,
                DropOff = card.DropOff,
                FromStops = card.DropOff && card.FromStops > 0 ? card.FromStops : -1,
                OneTrip = rides && card.Buses == 1 && card.DayTrips == 1,
                Left = card.LeftToday > 0 ? card.LeftToday : -1,
                StopMonthly = Shown(card.StopMonthly),
                BusesMonthly = Shown(card.BusesMonthly),
                OneBusMonthly = Shown(card.OneBusMonthly),
                Why = card.Why,
                Stuck = rides && card.StuckBuses > 0 ? card.StuckBuses : -1,
                SlowHome = rides && card.StuckBuses <= 0 && card.SlowHomeHours > 0 ? card.SlowHomeHours : -1,
                OpenMonth = card.Why == BusWhyNot.AreaClosed && openMonth >= 0 && openMonth < 12 ? openMonth : -1,
                Home = card.Home,
                Kept = card.KeptBuses > 1 ? card.KeptBuses : -1,
                RouteStops = card.RouteStops > 0 ? card.RouteStops : -1,
                RideMin = Minutes(card.RideHours),
                Choices = Shown(card.Choices),
            };
            row.Free = row.NextMin >= 0 ? Shown(card.FreeSeats) : -1;
            row.AllSeats = row.OnBoard >= 0 ? card.Buses * card.Seats : -1;
            row.NextDay = row.NextMin < 0 ? runs && card.OnDemand ? BusDay.WithGuests : BusDay.Today : card.NextUpHour >= 24.0 ? BusDay.Tomorrow : card.NextUpHour <= hour ? BusDay.Now : card.PowderRun ? BusDay.Powder : BusDay.Today;
            return true;
        }

        private static int Shown(int n) => Math.Max(-1, n);

        private static Choice[] Shown(List<BusChoice> choices)
        {
            if (choices == null || choices.Count == 0)
                return Array.Empty<Choice>();
            var shown = new Choice[choices.Count];
            for (int i = 0; i < shown.Length; i++)
                shown[i] = new Choice { Home = choices[i].Home, AddMin = Minutes(choices[i].AddHours), Can = choices[i].Can };
            return shown;
        }

        /// <summary>A length of time in minutes, rounded to SkiBusBoard.StepMin. -1 = not known.</summary>
        private static int Minutes(double hours) => hours >= 0.0 && hours <= 72.0 ? (int)Math.Round(hours * 60.0 / SkiBusBoard.StepMin, MidpointRounding.AwayFromZero) * SkiBusBoard.StepMin : -1;

        /// <summary>The card's lines about its buses. The building's own upkeep is not one of them (SkiResortHubUISystem.OwnCard).</summary>
        internal static void AddLines(ResortCard card, in Row r)
        {
            if (r.Why != BusWhyNot.None)
                card.Add(CardSlot.Now, CardFact.NoBusWhy, (int)r.Why, r.OpenMonth);
            else if (r.Stuck > 0)
                card.Add(CardSlot.Now, CardFact.BusStuck, r.Stuck, r.Buses);
            else if (r.SlowHome > 0)
                card.Add(CardSlot.Now, CardFact.BusSlowHome, r.SlowHome);
            if (r.Buses >= 0)
                card.Add(CardSlot.Now, CardFact.BusCount, r.Buses, r.MaxBuses);
            if (r.OneTrip)
                card.Add(CardSlot.Now, CardFact.BusOneTrip);
            if (!r.Home.Equals(default(EntityRef)))
                card.Add(CardSlot.Now, CardFact.BusShared);
            if (r.RouteStops > 0)
                card.Add(CardSlot.Now, CardFact.BusRouteStops, r.RouteStops);
            if (r.NextMin >= 0 || r.NextDay == BusDay.WithGuests)
                card.Add(CardSlot.Now, r.DropOff ? CardFact.BusNextHome : CardFact.BusNext, r.NextMin, (int)r.NextDay);
            if (r.Free >= 0)
                card.Add(CardSlot.Now, CardFact.BusFree, r.Free);
            if (r.LastMin >= 0)
                card.Add(CardSlot.Now, CardFact.BusLastHome, r.LastMin);
            if (r.FromStops > 0)
                card.Add(CardSlot.Now, CardFact.BusFromStops, r.FromStops);
            if (r.OnBoard >= 0)
                card.Add(CardSlot.Now, CardFact.BusOnBoard, r.OnBoard, r.AllSeats);
            if (r.Brought >= 0)
                card.Add(CardSlot.Now, CardFact.BusBrought, r.Brought);
            if (r.Cars >= 0)
                card.Add(CardSlot.Now, CardFact.BusCars, r.Cars);
            if (r.Spaces >= 0)
                card.Add(CardSlot.Now, CardFact.BusSpaces, r.Spaces);
            if (r.Left > 0)
                card.Add(CardSlot.Now, CardFact.BusNoSeat, r.Left);
            if (r.BusesMonthly >= 0)
                card.Add(CardSlot.Costs, CardFact.BusMonthly, r.BusesMonthly);
            if (r.Left > 0 && r.Buses >= 0 && r.Buses < r.MaxBuses)
                card.Add(CardSlot.Helps, CardFact.NeedsBus);
            if (r.Spaces == 0 && r.Why == BusWhyNot.None)
                card.Add(CardSlot.Helps, CardFact.NeedsBusParking);
        }

        /// <summary>`busStops` (bindings.ts BusStopRow): every field on every row.</summary>
        public static void Write(IJsonWriter writer, IReadOnlyList<Row> rows, Action<IJsonWriter, EntityRef> entity)
        {
            writer.ArrayBegin((uint)rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                writer.TypeBegin("SkiResortMod.BusStopRow");
                writer.PropertyName("stop");
                entity(writer, r.Stop);
                writer.PropertyName("buses");
                writer.Write(r.Buses);
                writer.PropertyName("maxBuses");
                writer.Write(r.MaxBuses);
                writer.PropertyName("seats");
                writer.Write(r.Seats);
                writer.PropertyName("buyPrice");
                writer.Write(r.BuyPrice);
                writer.PropertyName("sellPrice");
                writer.Write(r.SellPrice);
                writer.PropertyName("canBuy");
                writer.Write(r.CanBuy);
                writer.PropertyName("canSell");
                writer.Write(r.CanSell);
                writer.PropertyName("nextMin");
                writer.Write(r.NextMin);
                writer.PropertyName("nextDay");
                writer.Write((int)r.NextDay);
                writer.PropertyName("lastMin");
                writer.Write(r.LastMin);
                writer.PropertyName("onBoard");
                writer.Write(r.OnBoard);
                writer.PropertyName("allSeats");
                writer.Write(r.AllSeats);
                writer.PropertyName("brought");
                writer.Write(r.Brought);
                writer.PropertyName("left");
                writer.Write(r.Left);
                writer.PropertyName("stopMonthly");
                writer.Write(r.StopMonthly);
                writer.PropertyName("busesMonthly");
                writer.Write(r.BusesMonthly);
                writer.PropertyName("oneBusMonthly");
                writer.Write(r.OneBusMonthly);
                writer.PropertyName("why");
                writer.Write((int)r.Why);
                writer.PropertyName("stuck");
                writer.Write(r.Stuck);
                writer.PropertyName("slowHome");
                writer.Write(r.SlowHome);
                writer.PropertyName("openMonth");
                writer.Write(r.OpenMonth);
                writer.PropertyName("home");
                entity(writer, r.Home);
                writer.PropertyName("kept");
                writer.Write(r.Kept);
                writer.PropertyName("routeStops");
                writer.Write(r.RouteStops);
                writer.PropertyName("rideMin");
                writer.Write(r.RideMin);
                writer.PropertyName("free");
                writer.Write(r.Free);
                writer.PropertyName("cars");
                writer.Write(r.Cars);
                writer.PropertyName("spaces");
                writer.Write(r.Spaces);
                writer.PropertyName("station");
                writer.Write(r.Station);
                writer.PropertyName("dropOff");
                writer.Write(r.DropOff);
                writer.PropertyName("fromStops");
                writer.Write(r.FromStops);
                writer.PropertyName("choices");
                writer.ArrayBegin((uint)r.Choices.Length);
                foreach (Choice c in r.Choices)
                {
                    writer.TypeBegin("SkiResortMod.BusChoice");
                    writer.PropertyName("home");
                    entity(writer, c.Home);
                    writer.PropertyName("addMin");
                    writer.Write(c.AddMin);
                    writer.PropertyName("can");
                    writer.Write((int)c.Can);
                    writer.TypeEnd();
                }
                writer.ArrayEnd();
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }
    }
}
