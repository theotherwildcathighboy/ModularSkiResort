// Park and ride at a Ski Bus Station: which drivers park there, the homes that are asked, the cars that still have room, and the smaller circle of the
// parking census.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Fleet = SkiResortMod.Systems.SkiBusFleetRules;
using Park = SkiResortMod.Systems.SkiBusParkRules;
using Plan = SkiResortMod.Systems.SkiBusPlanRules;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using V = SkiResortMod.Systems.ParkingLaneVerdict;

namespace ResortBatch
{
    public static class SkiBusParkTests
    {
        private const string W = "bus parking";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Drivers(check);
            Day(check);
            Choosers(check);
            ChooserMorning(check);
            FullStation(check);
            TwoStations(check);
            DriveTimes(check);
            SecondDay(check);
            LaterRuns(check);
            int Asked(int found, int day)
            {
                int n = 0;
                for (int i = 0; i < found; i++)
                    n += Park.IsAsked(i, found, day) ? 1 : 0;
                return n;
            }
            check(Asked(0, 3) == 0 && Asked(1, 3) == 1 && Asked(Park.MostHomes, 3) == Park.MostHomes, W, "few homes: all of them");
            int wrong = 0;
            for (int found = Park.MostHomes + 1; found < 6000; found += 37)
                for (int day = -1; day < 3; day++)
                    wrong += Asked(found, day) == Park.MostHomes ? 0 : 1;
            check(wrong == 0 && Asked(1000000, 700) == Park.MostHomes, W, $"many homes: exactly {Park.MostHomes} of them, {wrong} wrong counts");
            check(!Park.IsAsked(-1, 10, 0) && !Park.IsAsked(10, 10, 0), W, "no home outside the list");
            foreach ((int own, int sent) in new[] { (0, 1700), (150, 1700), (399, 1), (400, 1700), (900, 1700) })
            {
                int ownAsked = Math.Min(own, Park.MostHomes), sentAsked = 0;
                for (int i = 0; i < sent; i++)
                    sentAsked += Park.IsAsked(i, sent, 700, Park.MostHomes - ownAsked) ? 1 : 0;
                check(Asked(own, 700) == ownAsked && sentAsked == Math.Min(sent, Park.MostHomes - ownAsked), W, $"{own} homes of the station come first, {sentAsked} of {sent} from a full one get the rest");
            }
            const int Many = 1700;
            int most = 0, gap = 0, never = 0;
            for (int i = 0; i < Many; i++)
            {
                gap = Park.IsAsked(i, Many, 0) ? 0 : gap + 1;
                most = Math.Max(most, gap);
                bool once = false;
                for (int day = 0; day < Many / Park.MostHomes + 1; day++)
                    once |= Park.IsAsked(i, Many, day);
                never += once ? 0 : 1;
            }
            check(most <= Many / Park.MostHomes && never == 0, W, $"spread over the list (gap {most}), and each one within {Many / Park.MostHomes + 1} days ({never} never)");

            int usable = (int)Math.Floor(40 * SkiDayRules.ParkingUsableShare);
            check(Park.Room(40, 0, 0) == usable && Park.Room(40, 10, 5) == usable - 15 && Park.Room(40, 38, 9) == 0 && Park.Room(0, 0, 0) == 0, W, "each driver needs a space, the cars on the way count");

            check(SkiParkingRules.ClassifyLane(0x40u, 1, 5.5f, 150f, false, Park.SpacesM) == V.Count && SkiParkingRules.ClassifyLane(0x40u, 1, 5.5f, 150.01f, false, Park.SpacesM) == V.TooFar &&
                  SkiParkingRules.ClassifyGarage(0x100u, 1, 40, 150f, false, Park.SpacesM) == V.Count && SkiParkingRules.ClassifyGarage(0x100u, 1, 40, 151f, false, Park.SpacesM) == V.TooFar, W,
                  "a station counts the spaces within 150 m");
            check(SkiParkingRules.FacilityNear(Park.SpacesM + SkiParkingRules.FacilityReachM, Park.SpacesM) && !SkiParkingRules.FacilityNear(Park.SpacesM + SkiParkingRules.FacilityReachM + 1f, Park.SpacesM), W,
                  "and looks at the parking halls that can reach into them");
            // the log counts each person once, at the last test he reached
            check(Enum.GetValues(typeof(BusAnswer)).Length == Enum.GetValues(typeof(CarAnswer)).Length - 7, W, "a new answer of a bus guest needs one for a driver too");
            for (int i = 0; i < (int)BusAnswer.Count; i++)
                check(Park.Of((BusAnswer)i).ToString() == (i == (int)BusAnswer.ChildAlone ? "Child" : ((BusAnswer)i).ToString()), W, $"the driver's answer for {(BusAnswer)i}: {Park.Of((BusAnswer)i)}");
            check(Park.Replaces(CarAnswer.NoSpace, CarAnswer.NotToday) && !Park.Replaces(CarAnswer.AllTheWay, CarAnswer.NoCar) && Park.Replaces(CarAnswer.NoSpace, CarAnswer.Early) &&
                  !Park.Replaces(CarAnswer.OneGoes, CarAnswer.Planned), W, "the last test counts, and to want a later run is not an end");
            var people = new int[(int)CarAnswer.Count];
            check(Park.Why(people, 0) == "nobody" && Park.Why(people, 7) == "7 not looked at", W, "nobody lives there, or no bus was still to come");
            people[(int)CarAnswer.NoneOwned] = 300;
            people[(int)CarAnswer.AllTheWay] = 900;
            people[(int)CarAnswer.NoCar] = 40;
            people[(int)CarAnswer.Away] = 5;
            people[(int)CarAnswer.Busy] = 2;
            people[(int)CarAnswer.NoSpace] = 3;
            check(Park.Why(people, 1260) == "300 in households without a car, 900 can drive to the hill, 40 whose car is in use or stands elsewhere, 7 not free (5 not at home, 2 busy), 3 no parking space left, 10 not looked at", W, "the reasons: " + Park.Why(people, 1260));

            check(Park.DriveM > SkiBusPlanRules.WalkM && Park.CarAtStopM >= Park.SpacesM, W, "who drives lives farther away than who walks");
        }

        /// <summary>A driver who lives 6 km from his lodge and 1 km from a station with room, and whose household is among those who park.</summary>
        private static Park.Driver Good => new Park.Driver { LodgeM = 6000f, StationM = 1000f, Bus = BusAnswer.Planned, Spaces = 5, Seats = 5, Roll = 0.0, People = 2 };

        private static void Drivers(Func<bool, string, string, bool> check)
        {
            void Is(Park.Driver d, DriverAnswer answer, string what) => check(Park.Judge(d) == answer, W, $"{what}: {Park.Judge(d)}, expected {answer}");
            Park.Driver With(Func<Park.Driver, Park.Driver> change) => change(Good);
            Is(Good, DriverAnswer.Parks, "a far home with the station on the way");
            Is(With(d => { d.LodgeM = Park.FromLodgeM; return d; }), DriverAnswer.Near, "a home at the limit is near");
            Is(With(d => { d.LodgeM = Park.FromLodgeM + 1f; return d; }), DriverAnswer.Parks, "a home a meter farther is not");
            Is(With(d => { d.LodgeM = float.NaN; return d; }), DriverAnswer.Near, "an unknown distance is no far home");
            Is(With(d => { d.StationM = 3000f; return d; }), DriverAnswer.NotOnWay, "a station half as far as the lodge is not on the way");
            Is(With(d => { d.StationM = 2999f; return d; }), DriverAnswer.Parks, "a station less than half as far is");
            Is(With(d => { d.StationM = 8000f; return d; }), DriverAnswer.NotOnWay, "a station beyond the lodge");
            Is(With(d => { d.Walks = true; return d; }), DriverAnswer.Walks, "a home within the walk of a stop");
            Is(With(d => { d.OneGoes = true; return d; }), DriverAnswer.OneGoes, "one adult per household");
            Is(With(d => { d.CarAway = true; return d; }), DriverAnswer.CarAway, "a car too far from where he is");
            Is(With(d => { d.Bus = BusAnswer.NoTimeUp; return d; }), DriverAnswer.NoTimeUp, "too late for the bus, or less than two hours to ski");
            Is(With(d => { d.Bus = BusAnswer.NoTimeHome; return d; }), DriverAnswer.NoTimeHome, "not home in time");
            Is(With(d => { d.Bus = BusAnswer.Early; return d; }), DriverAnswer.Early, "no bus at that hour");
            Is(With(d => { d.Bus = BusAnswer.NoSeat; return d; }), DriverAnswer.NoSeat, "a full bus");
            Is(With(d => { d.Seats = 0; return d; }), DriverAnswer.NoSeat, "seats that the walkers want");
            Is(With(d => { d.Spaces = 0; return d; }), DriverAnswer.NoSpace, "no parking space at the station");
            Is(With(d => { d.Roll = Park.TogetherShare; return d; }), DriverAnswer.ToHill, "the others drive to the hill while its lots have room");
            Is(With(d => { d.Roll = 0.999; d.LotsFull = true; return d; }), DriverAnswer.Parks, "with full lots at the hill all of them park at the station");
            foreach (Func<Park.Driver, Park.Driver> no in new Func<Park.Driver, Park.Driver>[]
                     { d => { d.LodgeM = Park.FromLodgeM; return d; }, d => { d.Seats = 0; return d; }, d => { d.Spaces = 0; return d; }, d => { d.OneGoes = true; return d; } })
                check(Park.Judge(With(d => { d.LotsFull = true; return no(d); })) != DriverAnswer.Parks, W, "full lots at the hill change no other test");

            check(Park.SeatsLeft(10, 0) == 10 && Park.SeatsLeft(10, 4) == 6 && Park.SeatsLeft(10, 10) == 0 && Park.SeatsLeft(10, 900) == 0, W, "people who walk to the stop get their seats first");
            check(Park.SeatsLeft(80, -1) == 0, W, "no seat for a driver before all homes near the stop were asked");
            check(Park.DriveHours(0.0) == Park.SetOutHours && Park.DriveHours(2000.0) > Park.DriveHours(1000.0) && Park.DriveHours(-5.0) == Park.SetOutHours, W, "the drive takes longer from farther away");

            // the third: one roll per household and day, others on other days, and no link to the roll for a day by bus
            const int Homes = 30000;
            int today = 0, both = 0, bus = 0, linked = 0;
            for (ulong home = 1; home <= Homes; home++)
            {
                bool parks = Park.DayRoll(home, 700) < Park.TogetherShare, rides = SkiBusPlanRules.DayRoll(home, 700) < Park.TogetherShare;
                today += parks ? 1 : 0;
                bus += rides ? 1 : 0;
                both += parks && Park.DayRoll(home, 701) < Park.TogetherShare ? 1 : 0;
                linked += parks && rides ? 1 : 0;
            }
            check(Math.Abs(today / (double)Homes - Park.TogetherShare) < 0.01, W, $"{today} of {Homes} households are among the third");
            check(Math.Abs(both / (double)today - Park.TogetherShare) < 0.02, W, $"{both} of these {today} again on the next day");
            check(Math.Abs(linked / (double)bus - Park.TogetherShare) < 0.02, W, $"{linked} of the {bus} households that would go by bus");

            var people = new int[(int)DriverAnswer.Count];
            check(Park.Drivers(people) == "0 drivers to the hill were looked at: 0 chosen", W, "no drivers: " + Park.Drivers(people));
            for (int i = 0; i < people.Length; i++)
                people[i] = 1;
            check(Park.Drivers(people).StartsWith("13 drivers", StringComparison.Ordinal) && Park.Drivers(people).Split(',').Length == people.Length, W, "each test has its words: " + Park.Drivers(people));
        }

        /// <summary>A morning with 600 drivers of 400 households. With a station the same people ski. The walkers get what they get without the drivers.</summary>
        private static void Day(Func<bool, string, string, bool> check)
        {
            foreach (bool full in new[] { false, true })
                foreach (int wanting in new[] { 0, 30, 500 })
                {
                    const int Drivers = 600, Homes = 400, Seats = 80, Spaces = 40;
                    int hill = 0, parked = 0, seats = Seats, spaces = Spaces;
                    var gone = new HashSet<int>();
                    bool twice = false;
                    for (int i = 0; i < Drivers; i++)
                    {
                        int home = i % Homes;
                        DriverAnswer answer = Park.Judge(new Park.Driver
                        {
                            LodgeM = 1000f + 6000f * home / Homes, StationM = 200f + home * 7919 % 4000, Bus = seats > 0 ? BusAnswer.Planned : BusAnswer.NoSeat, OneGoes = gone.Contains(home),
                            LotsFull = full, Spaces = spaces, Seats = Park.SeatsLeft(seats, wanting), Roll = Park.DayRoll((ulong)home + 1UL, 700),
                        });
                        if (answer != DriverAnswer.Parks)
                        {
                            hill++;
                            continue;
                        }
                        twice |= !gone.Add(home);
                        parked++;
                        seats--;
                        spaces--;
                    }
                    string day = $"lots {(full ? "full" : "with room")}, {wanting} walkers want a seat: {parked} park, {hill} go to the hill as before";
                    check(hill + parked == Drivers, W, "as many skiers as without a station, " + day);
                    check(!twice && spaces >= 0 && seats >= 0, W, "one adult per household, no space and no seat twice, " + day);
                    check(parked == 0 || seats >= wanting, W, "the walkers find their seats, " + day);
                    check(parked == 0 == wanting > Seats, W, "drivers get the seats that are left, " + day);
                }
            // the wish to ski is decided before the station is looked at
            string claims = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiDaySystem.Jobs.cs"));
            int roll = claims.IndexOf("!SkiDayRules.Hit(roll, bestP)", StringComparison.Ordinal), look = claims.IndexOf("ParksAtStation(", StringComparison.Ordinal);
            check(roll > 0 && look > roll && claims.IndexOf("ParksAtStation(", look + 1, StringComparison.Ordinal) < 0, W, "the job asks for the station once, after the roll for a ski day");
        }

        /// <summary>People who could drive to the hill and choose the bus: the roll, what is left for them, and the turn at the bus.</summary>
        private static void Choosers(Func<bool, string, string, bool> check)
        {
            check(Park.Share(1, false) == Park.AloneShare && Park.Share(2, false) == Park.TogetherShare && Park.Share(5, false) == Park.TogetherShare && Park.Share(2, true) == Park.FamilyShare && Park.Share(4, true) == Park.FamilyShare, W,
                  "the share by household");
            check(Park.AloneShare > Park.TogetherShare && Park.TogetherShare > Park.FamilyShare, W, "who lives alone takes the bus most often, families the least");
            foreach ((int people, bool children) in new[] { (1, false), (2, false), (4, true) })
            {
                double share = Park.Share(people, children);
                CarAnswer others = children ? CarAnswer.Family : CarAnswer.AllTheWay;
                check(Park.Chooses(6000f, 1000f, share - 0.001, people, children) == CarAnswer.Planned && Park.Chooses(6000f, 1000f, share, people, children) == others, W, $"a part of the households of {people} choose the bus");
                DriverAnswer Parks(double roll, bool full)
                {
                    Park.Driver d = Good;
                    d.People = people;
                    d.Children = children;
                    d.Roll = roll;
                    d.LotsFull = full;
                    return Park.Judge(d);
                }
                check(Parks(share - 0.001, false) == DriverAnswer.Parks && Parks(share, false) == (children ? DriverAnswer.Family : DriverAnswer.ToHill) && Parks(0.999, true) == DriverAnswer.Parks, W,
                      $"the same part of the drivers, and all of them with full lots: households of {people}");
            }
            check(Park.Chooses(2000f, 999f, 0.0, 2, false) == CarAnswer.Planned && Park.Chooses(2000f, 1000f, 0.0, 2, true) == CarAnswer.NotOnWay && Park.Chooses(float.NaN, 1000f, 0.0, 2, false) == CarAnswer.NotOnWay, W,
                  "nobody drives past the hill, or nearly as far as the hill, to take the bus");
            check(Park.Left(80, 0, 0) == 40 && Park.Left(80, 50, 0) == 15 && Park.Left(80, 80, 0) == 0 && Park.Left(80, 500, 0) == 0 && Park.Left(0, 0, 0) == 0, W, "half of what the others leave");
            check(Park.Left(80, -1, 0) == 0, W, "nobody chooses the bus before all homes that go first were asked");
            check(Park.Left(1, 0, 0) == 0, W, "the last seat stays for a driver to the hill");
            int free = 80, held = 0;
            while (Park.Left(free, 10, held) > 0)
            {
                free--;
                held++;
            }
            check(held == 35 && free == 45, W, $"one by one they take the same half: {held} of 70");
            // another stop of the ski area: 200 people there still sleep, and its bus takes 80 of them
            check(Park.Places(200, 80) == 80 && Park.Places(20, 80) == 20 && Park.Places(200, -5) == 0, W, "a bus keeps places at the hill for no more people than it can take");
            check(Park.Left(100, Park.Places(200, 80), 0) == 10 && Park.Left(100, Park.Places(200, 160), 0) == 0 && Park.Left(100, -1, 0) == 0, W, "the people near all stops go first at the hill");
            check(Park.GetsOn(3, 2) && !Park.GetsOn(2, 2) && !Park.GetsOn(0, 0), W, "the others who wait at the bus have their seats first");

            const int Homes = 30000;
            int today = 0, tomorrow = 0, parks = 0, rides = 0, bothParks = 0, bothRides = 0;
            for (ulong home = 1; home <= Homes; home++)
            {
                bool chooses = Park.ChooseRoll(home, 700) < Park.TogetherShare, drives = Park.DayRoll(home, 700) < Park.TogetherShare, skis = SkiBusPlanRules.DayRoll(home, 700) < 0.4;
                today += chooses ? 1 : 0;
                tomorrow += chooses && Park.ChooseRoll(home, 701) < Park.TogetherShare ? 1 : 0;
                parks += drives ? 1 : 0;
                rides += skis ? 1 : 0;
                bothParks += chooses && drives ? 1 : 0;
                bothRides += chooses && skis ? 1 : 0;
            }
            check(Math.Abs(today / (double)Homes - Park.TogetherShare) < 0.01 && Math.Abs(tomorrow / (double)today - Park.TogetherShare) < 0.02, W, $"{today} of {Homes} households choose the bus, {tomorrow} of them again on the next day");
            check(Math.Abs(bothParks / (double)parks - Park.TogetherShare) < 0.02 && Math.Abs(bothRides / (double)rides - Park.TogetherShare) < 0.02, W, "no link to the other two rolls of the day");

            SkiBusPlanRules.Offer run = Run(6.4, 0);
            check(SkiBusPlanRules.MayCome(run, 5.0, 0.2, 24.0, 22.0) && !SkiBusPlanRules.MayCome(run, 6.5, 0.2, 24.0, 22.0) && !SkiBusPlanRules.MayCome(run, 5.0, 0.2, 14.0, 22.0), W,
                  "who sleeps may still come when he wakes up before the bus leaves and has no work today, also with no seat now");

            check(Park.Open(80, 20, 80, 5) == 60 && Park.Open(160, 80, 80, 5) == 0 && Park.Open(160, 90, 80, 5) == 70, W, "only the free seats of a bus that leaves for others anyway");
            check(Park.Open(80, 0, 80, 5) == 0 && Park.Open(80, 0, 80, 0) == 80 && Park.Open(80, 0, 80, -1) == 0, W, "a parked bus waits for the people who go first, and for others when none of them is left");

            string line = Park.Guests(new[] { 0, 1, 4, 20, 0 }, new[] { 0, 1, 3, 18, 0 });
            check(line == "22 of 25 who set out by car parked near the station and arrived at the hill: 1 of 1 cannot drive to the hill, 3 of 4 were on their way to the hill, 18 of 20 could drive to the hill and chose the bus",
                  W, "the log line: " + line);

            foreach (bool skis in new[] { false, true })
                foreach (bool ownPlans in new[] { false, true })
                {
                    check(Park.MayAsk(CarGuest.NoWay, false, skis, ownPlans) == CarAnswer.Planned && Park.MayAsk(CarGuest.NoWay, true, skis, ownPlans) == CarAnswer.OneGoes, W,
                          "who cannot drive to the hill is asked unless one of the household went by the station");
                    check(Park.MayAsk(CarGuest.Chooses, true, skis, ownPlans) == CarAnswer.OneGoes, W, "one of a household chooses the bus on a day");
                }
            check(Park.MayAsk(CarGuest.Chooses, false, false, false) == CarAnswer.Planned, W, "a household without a ski day may choose the bus");
            check(Park.MayAsk(CarGuest.Chooses, false, true, false) == CarAnswer.OneGoes, W, "a household with a ski day by another way does not choose the bus");
            check(Park.MayAsk(CarGuest.Chooses, false, false, true) == CarAnswer.AllTheWay, W, "tourists and pass holders do not choose the bus");

            var last = new ChoseBus<int>();
            last.Goes(1, CarGuest.Chooses, 700);
            last.Goes(2, CarGuest.Chooses, 700);
            last.Goes(3, CarGuest.Chooses, 700);
            last.Goes(4, CarGuest.Chooses, 700);
            last.EndDay(700);
            check(last.Has(1) && last.Has(4), W, "on the way home after midnight he still gets on after the others");
            last.Goes(1, CarGuest.Driver, 701);
            last.Goes(2, CarGuest.None, 701);
            last.Goes(3, CarGuest.Chooses, 701);
            check(!last.Has(1) && !last.Has(2) && last.Has(3) && last.Has(4), W, "who comes as a driver or on foot the next day gets on like them");
            last.EndDay(701);
            check(last.Has(3) && !last.Has(4) && last.Any, W, "one day later he is forgotten");
        }

        private static SkiBusPlanRules.Offer Run(double leaves, int seats) => new SkiBusPlanRules.Offer
        {
            Runs = true, Sure = true, Ready = leaves, Latest = leaves, Up = 2.8, Home = 4.2, Night = 4.2, NightRide = true, Seats = seats,
        };

        /// <summary>The morning of a station, by the rules of step D. Sleep as in the game: awake from 04:12 to 09:00, to bed 16.8 h later.</summary>
        private sealed class Morning
        {
            public int Walking, Far, Buses;        // people near the stops and in the homes with a car trip, buses with 80 seats each
            public double Part = 1.0, NoWay, Wish = 0.39, Cars = 0.44, LaterHold = SkiBusRideRules.ParkHold, Ride = 2.1, Grows = SkiBusRideRules.LaterFactor;   // Grows: the ride from 10:00 on
            public double FarM = 800.0, Slow = 1.0;   // the farthest home with a car trip, from 500 m on, and what the station has learned (LearnDrive)
            public int Spaces = 300, Drivers = 4, Hill = 634, OwnWay = 30;   // OwnWay: people of the far homes who go to the hill by another way
            public readonly HashSet<int> Walkers = new HashSet<int>(), Others = new HashSet<int>();   // who has a seat. Others: cannot drive to the hill, or was on the way there
            public readonly HashSet<int> Own = new HashSet<int>(), ByBus = new HashSet<int>();   // people of the far homes: by another way, by the station
            public readonly HashSet<int> NoSeat = new HashSet<int>();   // who walks and found no seat, at his last look
            public int Chose, Gone;
            public int ByCar => Others.Count + Chose;
            public bool Twice;   // a second one of a household, or one of a household that has a ski day, chose the bus

            private struct Person
            {
                public int Home, Size;
                public bool Children;   // in his household
                public double FreeFrom, HomeBy;
                public bool Car, Asleep;   // not Asleep: away or busy until FreeFrom, and nobody can tell for how long
            }

            public Morning Play(int seed)
            {
                var random = new Random(seed);
                Person[] near = People(random, Walking), far = People(random, Far);
                Families(new Random(seed + 9000), far);
                SkiBusRideRules.RideTimes times = SkiBusRideRules.FromRoad(Ride * SkiBusRideRules.DriveSecondsPerHour);
                times.UpLater = times.UpMorning * Grows;
                SkiBusRideRules.Day day = SkiBusRideRules.DayOf(true, 9.0, 22.0, times, hasCoach: true);
                day.LaterHold = LaterHold;
                int planned = 0, chose = 0, cars = 0, carsChose = 0;
                int bus = 0, aboard = 0;
                double ready = day.FirstLeave, last = 0.0;   // last: the last guest of this bus is there
                var driverAt = new List<double>();
                for (int i = 0; i < Drivers; i++)
                    driverAt.Add(5.0 + random.NextDouble() * 1.2);
                var ownAt = new List<(double Hour, int Who)>();
                var other = new Random(seed + 5000);
                for (int i = 0; i < OwnWay && Far > 0; i++)
                    ownAt.Add((4.0 + other.NextDouble() * 8.0, other.Next(Far)));
                HashSet<int> gone = new HashSet<int>(), skis = new HashSet<int>();   // households: one went by the station, one went by another way
                bool Room() => planned + Own.Count < Hill;
                void OwnTrips(double until)
                {
                    foreach ((double at, int who) in ownAt)
                        if (at <= until && !ByBus.Contains(who) && Room())
                        {
                            Own.Add(who);
                            skis.Add(far[who].Home);
                        }
                    ownAt.RemoveAll(trip => trip.Hour <= until);
                }
                for (double hour = 4.0; hour < 14.0; hour += 0.1)
                {
                    aboard = planned - Gone;
                    double latest = SkiBusRideRules.LatestLeave(day, times, ready);
                    if (aboard > 0 && hour >= ready && (hour >= latest || aboard >= 80 && hour >= last))
                    {
                        Gone += Math.Min(80, aboard);
                        bus++;
                        ready = hour + SkiBusRideRules.MinStand;
                    }
                    else if (aboard == 0 && hour > ready)
                        ready = hour;   // it stands there until somebody wants a ride
                    // the buses stand at the stop, and all their seats are one pool
                    int Seats() => (Buses - bus) * 80 - (planned - Gone);
                    SkiBusPlanRules.Offer Next(int seats) => new SkiBusPlanRules.Offer
                    {
                        Runs = bus < Buses && ready + times.Up(ready) <= day.LastArrive, Sure = true, Ready = ready, Latest = SkiBusRideRules.LatestLeave(day, times, ready),
                        Up = times.Up(ready), Home = 4.2, Night = 4.2, NightRide = true, Seats = seats,
                        Goes = SkiBusRideRules.IsLater(day, times, ready) ? SkiBusRideRules.LatestLeave(day, times, ready) : 0.0,
                    };
                    if (!Next(0).Runs)
                        break;
                    int later = 0, wants = 0, anyTime = 0, carsWanted = 0;
                    for (int i = 0; i < near.Length; i++)
                    {
                        if (Walkers.Contains(i) || SkiBusPlanRules.DayRoll((ulong)near[i].Home + 1UL, 700) >= Wish)
                            continue;
                        SkiBusPlanRules.Offer run = Next(Seats());
                        if (near[i].FreeFrom > hour)
                        {
                            bool now = SkiBusPlanRules.MayCome(run, near[i].Asleep ? near[i].FreeFrom : hour, 0.2, near[i].HomeBy, 22.0);
                            later += now ? 1 : 0;
                            anyTime += now || SkiBusPlanRules.MayComeAnyTime(run, near[i].Asleep ? near[i].FreeFrom : hour, 0.2, near[i].HomeBy, 22.0) ? 1 : 0;
                            continue;
                        }
                        switch (SkiBusPlanRules.Judge(run, hour, 0.2, near[i].HomeBy, 22.0))
                        {
                            case BusAnswer.Planned when !Room():
                                later++;
                                anyTime++;
                                break;
                            case BusAnswer.Planned:
                                Walkers.Add(i);
                                planned++;
                                last = Math.Max(last, hour + 0.2);
                                break;
                            case BusAnswer.Early: wants++; break;
                            case BusAnswer.NoSeat:
                                NoSeat.Add(i);
                                wants++;
                                break;
                        }
                    }
                    NoSeat.ExceptWith(Walkers);
                    for (int i = driverAt.Count - 1; i >= 0; i--)
                        if (driverAt[i] <= hour)
                        {
                            driverAt.RemoveAt(i);
                            if (Park.SeatsLeft(Seats(), wants) <= 0 || Spaces <= cars || !Room())
                                continue;
                            Others.Add(1000000 + i);
                            planned++;
                            cars++;
                        }
                    OwnTrips(hour);
                    for (int group = 0; group < 2; group++)   // first who cannot drive to the hill
                        for (int i = 0; i < far.Length; i++)
                        {
                            int home = far[i].Home;
                            double meters = FarM <= 800.0 ? FarM : Math.Sqrt(0.25 + (FarM * FarM / 1e6 - 0.25) * Park.DayRoll((ulong)home + 77UL, 3)) * 1000.0, way = Park.DriveHours(meters);
                            bool noWay = Park.DayRoll((ulong)home + 1UL, 5) < NoWay;
                            if (noWay != (group == 0) || !far[i].Car || Own.Contains(i) || SkiBusPlanRules.DayRoll((ulong)home + 900001UL, 700) >= Wish)
                                continue;
                            if (!noWay && Park.Chooses(6000f, 800f, Park.ChooseRoll((ulong)home + 1UL, 700) / Part, far[i].Size, far[i].Children) != CarAnswer.Planned)
                                continue;
                            if (Park.MayAsk(noWay ? CarGuest.NoWay : CarGuest.Chooses, gone.Contains(home), skis.Contains(home), ownPlans: false) != CarAnswer.Planned)
                                continue;
                            int seats = noWay ? Park.SeatsLeft(Seats(), wants) : Park.Left(Park.Open(Seats(), planned - Gone, 80, wants + anyTime), wants + later, chose);
                            int spaces = noWay ? Spaces - cars : Park.Left(Spaces - cars, carsWanted, carsChose);
                            SkiBusPlanRules.Offer run = Next(seats);
                            run.Spare = Park.Spare(meters, Slow);
                            if (far[i].FreeFrom > hour)
                            {
                                bool now = noWay && SkiBusPlanRules.MayCome(run, far[i].Asleep ? far[i].FreeFrom : hour, way, far[i].HomeBy, 22.0);
                                bool ever = now || noWay && SkiBusPlanRules.MayComeAnyTime(run, far[i].Asleep ? far[i].FreeFrom : hour, way, far[i].HomeBy, 22.0);
                                later += now ? 1 : 0;
                                anyTime += ever ? 1 : 0;
                                carsWanted += ever ? 1 : 0;
                                continue;
                            }
                            BusAnswer answer = SkiBusPlanRules.Judge(run, hour, way, far[i].HomeBy, 22.0);
                            bool waits = noWay && (answer == BusAnswer.Early || answer == BusAnswer.NoSeat || answer == BusAnswer.Planned && spaces <= 0);
                            wants += waits ? 1 : 0;
                            carsWanted += waits ? 1 : 0;
                            if (answer != BusAnswer.Planned || spaces <= 0)
                                continue;
                            if (noWay && !Room())
                            {
                                later++;
                                anyTime++;
                                carsWanted++;
                                continue;
                            }
                            if (!noWay && Park.Left(Hill - planned - Own.Count, wants + anyTime, chose) <= 0)
                                continue;
                            Twice |= !gone.Add(home) || !noWay && skis.Contains(home);
                            ByBus.Add(i);
                            planned++;
                            last = Math.Max(last, hour + way + run.Spare);
                            cars++;
                            if (noWay)
                                Others.Add(i);
                            else
                            {
                                chose++;
                                carsChose++;
                            }
                        }
                }
                OwnTrips(24.0);   // after the last bus too
                Chose = chose;
                return this;
            }

            /// <summary>Of 20 households: 5 with one person, 9 with two or three adults, 6 with children. An assumption: 2.3 people each, as measured in a city. Children have no car.</summary>
            private static void Families(Random random, Person[] people)
            {
                for (int i = 0, home = 0; i < people.Length; home++)
                {
                    int kind = random.Next(20), size = kind < 5 ? 1 : kind < 13 ? 2 : kind < 14 ? 3 : 3 + random.Next(2);
                    for (int k = 0; k < size && i < people.Length; k++, i++)
                    {
                        people[i].Home = home;
                        people[i].Size = size;
                        people[i].Children = kind >= 14;
                        people[i].Car &= kind < 14 || k < 2;
                    }
                }
            }

            /// <summary>The shares of the people near the stop of bridgeParkRide1: a quarter never at home, and 1 in 5 busy or at work all morning.</summary>
            private static Person[] People(Random random, int count)
            {
                var people = new Person[count];
                for (int i = 0; i < count; i++)
                {
                    double wakes = 4.2 + random.NextDouble() * 4.8, kind = random.NextDouble(), works = random.NextDouble();
                    people[i] = new Person
                    {
                        Home = i * 10 / 23, Car = random.NextDouble() < 0.44, Asleep = kind > 0.43, HomeBy = works < 0.1 ? wakes + 4.0 : wakes + 16.8,
                        FreeFrom = kind > 0.43 ? wakes : kind > 0.33 ? 5.0 + 50.0 * (kind - 0.33) : 99.0,
                    };
                }
                return people;
            }
        }

        /// <summary>Which station is full for cars, and where people drive.</summary>
        private static void FullStation(Func<bool, string, string, bool> check)
        {
            check(Park.IsFull(false, 60, 1) && Park.IsFull(true, 60, 0), W, "60 people who walk find no seat (bridgeParkRide1): full, and full again without the cars");
            check(!Park.IsFull(false, 0, 0) && !Park.IsFull(true, 0, 0) && !Park.IsFull(false, 4, 0) && Park.IsFull(true, 4, 0), W, "a family without a seat makes no station full, and keeps a full one full");
            check(!Park.IsFull(false, 20, 30) && !Park.IsFull(true, 20, 30), W, "without the 30 cars all who walk would have had a seat");
            check(!Park.IsFull(false, 60, 0, canTake: 80) && Park.IsFull(false, 90, 0, canTake: 80) && Park.IsFull(false, 60, 0, canTake: -5), W, "one bus stands full and can come back for 80: not full within the day, unless more are left");

            int Station(float[] meters, bool[] full)
            {
                int best = -1;
                for (int k = 0; k < meters.Length; k++)
                    if (Park.IsBetter(meters[k], full[k], best < 0 ? float.PositiveInfinity : meters[best], best < 0 || full[best]))
                        best = k;
                return best;
            }
            check(Station(new[] { 300f, 900f, 2000f }, new[] { true, false, false }) == 1 && Station(new[] { 2000f, 900f, 300f }, new[] { false, false, true }) == 1, W, "past the full station to the nearest other one");
            check(Station(new[] { 900f, 300f }, new[] { false, false }) == 1 && Station(new[] { 900f, 300f }, new[] { true, true }) == 1 && Station(new[] { 900f }, new[] { true }) == 0, W, "the nearest when none is full, and when all are");
        }

        /// <summary>The time for the way to a station, learned from who came. Day after day 20 people set out so that they are there for the last bus by the time they are given.</summary>
        private static void DriveTimes(Func<bool, string, string, bool> check)
        {
            check(Park.LearnDrive(1.0, false) == 1.0 && Park.LearnDrive(1.0, true) < 1.15, W, "nobody is given less than on free streets, and one guest who was lost for a day is no lesson");
            check(!Park.IsLate(1.0, 2000.0, 9.0, missed: false) && Park.IsLate(1.0, 2000.0, 9.0, missed: true) && !Park.IsLate(1.0, 2000.0, 1.0, missed: true) && !Park.IsLate(1.0, 2000.0, double.NaN, missed: true), W,
                  "late is who missed the bus because of the streets. Who needed longer and got on is not");
            check(Park.Spare(3000.0, 1.0) == 0.0 && Math.Abs(Park.Spare(3000.0, 1.25) - Park.DriveHours(3000.0) / 4.0) < 1e-9, W, "on free streets nobody sets out sooner");
            double most = 1.0;
            for (int i = 0; i < 100; i++)
                most = Park.LearnDrive(most, true);
            check(most == Park.MostSlow, W, "never more than MostSlow");
            for (int day = 0; day < 6; day++)
                most = Park.ForgetDrive(most);
            check(most > 1.0 && most < 1.01, W, $"without cars it is as on free streets again within a week: {most:F3}");

            double Late(double jam, out double slow)   // the part that is late in the second week, when everybody sets out at the last minute
            {
                var random = new Random(7);
                slow = 1.0;
                int late = 0, all = 0;
                for (int day = 0; day < 14; day++)
                    for (int i = 0; i < 20; i++)
                    {
                        double meters = 500.0 + random.NextDouble() * 2500.0, took = Park.DriveHours(meters) * jam * (0.7 + 0.6 * random.NextDouble());
                        bool isLate = Park.IsLate(slow, meters, took, missed: true);
                        late += day >= 7 && isLate ? 1 : 0;
                        all += day >= 7 ? 1 : 0;
                        slow = Park.LearnDrive(slow, isLate);
                    }
                return late / (double)all;
            }
            foreach (double jam in new[] { 0.75, 0.9, 1.0 })
            {
                double late = Late(jam, out double slow);
                check(late < 0.3 && slow <= Park.MostSlow, W, $"ways of {jam:F2} times the expected time: {late:P0} late in the second week, given {slow:F2} times");
            }

            // free streets, and a part of the guests needs 3.5 times as long every day
            double[] Days(double slow, int cars, double lost, int days, int seed)   // the factor after each day
            {
                var random = new Random(seed);
                var after = new double[days];
                for (int day = 0; day < days; day++)
                {
                    bool late = false;
                    for (int i = 0; i < cars; i++)
                    {
                        double meters = 500.0 + random.NextDouble() * 2500.0, took = Park.DriveHours(meters) * (random.NextDouble() < lost ? 3.5 : 0.5 + 0.5 * random.NextDouble());
                        bool isLate = Park.IsLate(slow, meters, took, missed: true);
                        late |= isLate;
                        slow = Park.LearnDrive(slow, isLate);
                    }
                    after[day] = slow = late ? slow : Park.ForgetDrive(slow);
                }
                return after;
            }
            foreach (int cars in new[] { 0, 1, 3, 20 })
            {
                double[] after = Days(Park.MostSlow, cars, 0.0, 7, 7);
                check(after[2] < 1.05 && after[6] < 1.005, W, $"from {Park.MostSlow:F2} with {cars} cars a day on free streets: {after[2]:F3} after 3 days, {after[6]:F3} after a week");
            }
            foreach (int cars in new[] { 3, 20, 60 })
            {
                double sum = 0.0, most5 = 0.0;
                double[] after = Days(Park.MostSlow, cars, 0.05, 210, 11);
                for (int day = 10; day < after.Length; day++)
                {
                    sum += after[day] / (after.Length - 10);
                    most5 = Math.Max(most5, after[day]);
                }
                check(sum < 1.06, W, $"{cars} cars a day, 1 in 20 always needs 3.5 times as long: given {sum:F2} times on average, {most5:F2} at most");
            }
        }

        /// <summary>Two days of a station in a jammed town (parkride-winter-r487b). On the first 18 guests came by car and 4 of them missed the last bus. On the second the buses left at 06:45
        /// and 08:30, with rides of 4.4 and 6.0 hours. What a station learns must never keep everybody away the next day.</summary>
        private static void SecondDay(Func<bool, string, string, bool> check)
        {
            double learned = 1.0;
            for (int i = 0; i < 18; i++)
                learned = Park.LearnDrive(learned, i >= 14);   // the last ones, as it is worst for the next day
            double Guests(double slow, double lesson, out int noTime)   // of 153 free people. lesson: how many times longer the way counts also for the day
            {
                var random = new Random(9);
                const int people = 30600;
                int planned = 0;
                noTime = 0;
                for (int i = 0; i < people; i++)
                {
                    double meters = 500.0 + 2500.0 * random.NextDouble(), wakes = 4.0 + 5.0 * random.NextDouble(), homeBy = 21.0 + 4.8 * random.NextDouble(), roll = random.NextDouble();
                    double way = Park.DriveHours(meters) * lesson;
                    BusAnswer last = BusAnswer.NotToday;
                    for (double hour = wakes; hour < 9.0 && last != BusAnswer.Planned; hour += 0.1)
                    {
                        bool first = hour <= 6.75;
                        var run = new SkiBusPlanRules.Offer
                        {
                            Runs = hour <= 8.5, Sure = true, Ready = first ? 5.25 : 7.0, Latest = first ? 6.75 : 8.5, Up = first ? 4.4 : 6.0, Home = 3.4, Night = 3.4, NightRide = true, Seats = 80,
                            Spare = Park.Spare(meters, slow),
                        };
                        BusAnswer answer = SkiBusPlanRules.Judge(run, hour, way, homeBy, 22.0);
                        double skis = Math.Min(22.0, SkiBusPlanRules.SkiUntil(run, way, homeBy)) - SkiBusPlanRules.Arrives(run, hour, way);
                        bool Wants(double skiHours) => roll < SkiBusPlanRules.DayChance(0.18, 0.0, SkiBusPlanRules.TripWorth(skiHours, 2.0 * way + run.Up + run.Home));
                        answer = Wants(skis) ? answer : SkiBusPlanRules.StaysHome(answer, Wants(SkiBusPlanRules.EnoughSki));
                        last = SkiBusPlanRules.Replaces(answer, last) ? answer : last;
                    }
                    planned += last == BusAnswer.Planned ? 1 : 0;
                    noTime += last == BusAnswer.NoTimeUp || last == BusAnswer.NoTimeHome ? 1 : 0;
                }
                noTime = noTime * 153 / people;
                return planned * 153.0 / people;
            }
            double free = Guests(1.0, 1.0, out _), next = Guests(learned, 1.0, out int late), worst = Guests(Park.MostSlow, 1.0, out int lateAtWorst), before = Guests(1.0, 2.4, out int lateBefore);
            string what = $"of 153 free people {free:F1} plan a day with nothing learned, {next:F1} with {learned:F2} after that morning, {worst:F1} at the most, {before:F1} when 2.4 times the way also shortened the day. No time: {late}, {lateAtWorst}, {lateBefore}";
            check(learned > 1.1 && learned <= Park.MostSlow && next >= 0.4 * free && worst >= 0.4 * free && before < 0.1, W, what);
            check(late > 0 && lateAtWorst >= late && SkiBusPlanRules.StaysHome(BusAnswer.NoTimeUp, false) == BusAnswer.NotToday && SkiBusPlanRules.StaysHome(BusAnswer.NoSeat, true) == BusAnswer.NotToday &&
                  SkiBusPlanRules.StaysHome(BusAnswer.NoTimeHome, true) == BusAnswer.NoTimeHome && SkiBusPlanRules.StaysHome(BusAnswer.Asleep, false) == BusAnswer.Asleep, W, "the log says too late, and not no wish: " + what);
        }

        private sealed class Comer
        {
            public bool Car;
            public double Meters, Way, Needs, Free, HomeBy, Roll, At, Until;
            public int State;   // 0 at home, 1 on the way or waiting, 2 aboard or at the hill, 3 missed it
        }

        private struct Mornings
        {
            public int Cars, Walkers, Stranded, Later, None, Short;
            public double Stand, Ski;
        }

        /// <summary>Two weeks of mornings at one station by the rules of the bus system: the order, the offer and the board. <paramref name="wakes"/>: the first people are up then.</summary>
        private static Mornings Play(int buses, double ride, double home, int cars, int walkers, double wakes, double laterHold, int weeks)
        {
            var sum = new Mornings();
            Rides.RideTimes t = new Rides.RideTimes { UpMorning = ride, UpLater = ride, DownMorning = ride, DownLater = ride, Home = home, Night = ride };
            t.HomePlan.Hours = home;
            t.NightPlan.Hours = ride;
            Rides.Day d = Rides.DayOf(true, 9.0, 22.0, t, true);
            d.LaterHold = laterHold;
            double slow = 1.0;
            for (int day = 0; day < 14 * weeks; day++)
            {
                slow = day % 14 == 0 ? 1.0 : slow;
                var random = new Random(day);
                var men = new List<Comer>();
                for (int i = 0; i < cars + walkers; i++)
                {
                    var m = new Comer { Car = i < cars, Free = wakes + (9.0 - wakes) * random.NextDouble(), HomeBy = 21.0 + 4.8 * random.NextDouble(), Roll = random.NextDouble() };
                    m.Meters = Math.Sqrt(0.25 + 8.75 * random.NextDouble()) * 1000.0;
                    m.Way = m.Car ? Park.DriveHours(m.Meters) : 2.0 * Math.Sqrt(random.NextDouble());
                    m.Needs = m.Way * (!m.Car ? 1.0 : random.Next(20) == 0 ? 2.5 : 0.75 + 0.45 * random.NextDouble());
                    men.Add(m);
                }
                var fleet = new List<Fleet.Bus>();
                for (int i = 0; i < buses; i++)
                    fleet.Add(new Fleet.Bus { Where = Plan.At.Stop, Able = true, HasPlace = true, CanStand = true });
                var since = new double[buses];
                var aboard = new List<Comer>[buses];
                for (int i = 0; i < buses; i++)
                    aboard[i] = new List<Comer>();
                SkiBusBoard.Kept kept = default;
                bool ranUp = false, late = false;
                double shown = -1.0;
                int shownFor = -1, came = 0;
                for (int step = 80; step < 290; step++)
                {
                    double hour = step * 0.05;
                    int loader = fleet.FindIndex(b => b.Where == Plan.At.Stop);
                    for (int i = 0; i < buses; i++)
                    {
                        Fleet.Bus b = fleet[i];
                        b.Loads = i == loader;
                        b.Stood = hour - since[i];
                        b.Up = aboard[i].Count;
                        b.Where = b.Where == Plan.At.Up && b.Stood >= ride ? Plan.At.Hill : b.Where;
                        b.Up = b.Where == Plan.At.Hill ? 0 : b.Up;
                        fleet[i] = b;
                    }
                    foreach (Comer m in men.Where(m => m.State == 1 && m.At <= hour).OrderBy(m => m.At))
                        if (loader >= 0 && aboard[loader].Count < 80)
                        {
                            aboard[loader].Add(m);
                            m.State = 2;
                            came += m.Car ? 1 : 0;
                        }
                        else if (loader < 0)
                        {
                            m.State = 3;
                            sum.Stranded += m.Needs <= m.Way * slow + 1e-6 ? 1 : 0;
                            bool tooLate = Park.IsLate(slow, m.Meters, m.Needs, true);
                            late |= m.Car && tooLate;
                            slow = m.Car ? Park.LearnDrive(slow, tooLate) : slow;
                        }
                    Rides.People people = new Rides.People { Seats = 80, Waiting = men.Count(m => m.State == 1 && m.At <= hour), Coming = men.Count(m => m.State == 1 && m.At > hour) };
                    people.Comes = men.Where(m => m.State == 1 && m.At > hour).Select(m => m.Car ? double.PositiveInfinity : m.At - hour).ToList();
                    for (int i = 0; loader >= 0 && i < buses; i++)
                    {
                        if (fleet[i].Where != Plan.At.Stop)
                            continue;
                        Fleet.Bus b = fleet[i];
                        b.Up = aboard[i].Count;
                        fleet[i] = b;
                        people.Named = kept.For(hour, loader + 1);
                        Rides.Order order = Fleet.Decide(d, t, hour, ranUp, people, new Rides.Home { Seats = 80 }, fleet, i, true, out bool parks);
                        since[i] = parks ? hour : since[i];
                        b.Stood = hour - since[i];
                        if (order == Rides.Order.Go)
                        {
                            foreach (Comer m in aboard[i])
                            {
                                sum.Cars += m.Car ? 1 : 0;
                                sum.Walkers += m.Car ? 0 : 1;
                                sum.Stand = Math.Max(sum.Stand, hour - m.At);
                                sum.Ski += m.Until - hour - ride;
                                sum.Short += m.Until - hour - ride < SkiDayRules.MinStayHours - 0.1 ? 1 : 0;
                                slow = m.Car ? Park.LearnDrive(slow, false) : slow;
                            }
                            b.Where = Plan.At.Up;
                            b.Loads = false;
                            since[i] = hour;
                            ranUp = true;
                            for (int k = 0; k < buses; k++)
                                since[k] = fleet[k].Where == Plan.At.Stop && k != i ? hour : since[k];
                        }
                        fleet[i] = b;
                    }
                    loader = fleet.FindIndex(b => b.Where == Plan.At.Stop);
                    if (loader < 0)
                        continue;
                    Fleet.Bus first = fleet[loader];
                    first.Loads = true;
                    fleet[loader] = first;
                    Fleet.Lead lead = Fleet.LeadOf(people, fleet, buses, loader, 80 * buses - people.Waiting - people.Coming - aboard.Sum(a => a.Count), false);
                    Plan.Offer offer = Plan.OfferOf(d, t, hour, lead.Where, hour - first.Stood, 0.0, 0.0, lead.Seats);
                    Plan.Offer loads = Plan.OfferOf(d, t, hour, Plan.At.Stop, hour - first.Stood, 0.0, 0.0, 80 - first.Up - people.Waiting - people.Coming);
                    double says = Fleet.NextUp(d, t, hour, ranUp, people, fleet, loader, loader + 1, lead.Bus, ref offer, ref loads, ref kept).Hour;
                    offer = lead.Bus != loader || loads.Seats <= 0 ? Plan.Behind(offer, d, t, loads.Latest) : offer;
                    sum.Later += shownFor == loader && shown > hour && says > shown + 1e-6 && first.Up > 0 ? 1 : 0;
                    shown = says;
                    shownFor = loader;
                    for (int i = 0; step % 5 == 0 && i < men.Count; i++)
                    {
                        Comer m = men[i];
                        if (m.State != 0 || hour < m.Free || hour >= 12.0)
                            continue;
                        offer.Spare = m.Car ? Park.Spare(m.Meters, slow) : 0.0;
                        if (Plan.Judge(offer, hour, m.Way, m.HomeBy, 22.0) != BusAnswer.Planned)
                            continue;
                        double ski = Math.Min(22.0, Plan.SkiUntil(offer, m.Way, m.HomeBy)) - Plan.Arrives(offer, hour, m.Way);
                        if (m.Roll >= Plan.TripWorth(ski, 2.0 * m.Way + offer.Up + offer.Home))
                            continue;
                        m.State = 1;
                        m.At = hour + m.Needs;
                        m.Until = Math.Min(22.0, Plan.SkiUntil(offer, m.Way, m.HomeBy));
                        offer.Seats--;
                    }
                }
                slow = late ? slow : Park.ForgetDrive(slow);
                sum.None += came == 0 ? 1 : 0;
            }
            return sum;
        }

        /// <summary>A run after the first hour of the morning waits for people who come by car (Day.LaterHold). Nobody who was told a run and is on time misses it, and the hour on the
        /// board never gets later for those aboard.</summary>
        private static void LaterRuns(Func<bool, string, string, bool> check)
        {
            foreach ((double ride, double home) in new[] { (4.4, 4.4), (4.4, 5.8), (3.2, 5.8), (2.0, 2.0) })
                foreach (int buses in new[] { 1, 2, 4 })
                    foreach ((int cars, int walkers, double wakes) in new[] { (88, 12, 4.2), (88, 3, 5.2), (0, 12, 4.2), (0, 100, 4.2), (0, 400, 4.2) })
                    {
                        const int weeks = 2;
                        Mornings was = Play(buses, ride, home, cars, walkers, wakes, 0.0, weeks), now = Play(buses, ride, home, cars, walkers, wakes, Rides.ParkHold, weeks);
                        double n = 14.0 * weeks, seats = Math.Max(1.0, now.Cars + now.Walkers), seatsWas = Math.Max(1.0, was.Cars + was.Walkers);
                        string what = FormattableString.Invariant($"ride {ride} h, home {home} h, {buses} bus(es), {cars} by car, {walkers} walkers, first ones up at {wakes}: {was.Cars / n:F1} -> {now.Cars / n:F1} drivers and {was.Walkers / n:F1} -> {now.Walkers / n:F1} walkers a day, days with no driver {was.None} -> {now.None} of {n}, stand {was.Stand:F1} -> {now.Stand:F1} h, skiing {was.Ski / seatsWas:F1} -> {now.Ski / seats:F1} h, on time but no bus {was.Stranded} -> {now.Stranded}, hour moved later {was.Later} -> {now.Later}, too short {was.Short} -> {now.Short}");
                        check(now.Short <= Math.Max(was.Short, 0.01 * (now.Cars + now.Walkers)), W, "who was told a run has two hours of skiing: " + what);
                        check(now.Stranded <= was.Stranded && now.Later <= was.Later && now.Stand <= Math.Max(was.Stand, Rides.ParkHold + 0.35), W, what);
                        check(cars == 0 || (buses == 1 ? now.Cars >= was.Cars : now.Cars >= was.Cars + 4.0 * n), W, "more people come by car: " + what);
                        check(cars > 0 || now.Walkers >= 0.96 * was.Walkers, W, "where nobody comes by car, about as many people walk to the bus: " + what);
                    }
            // with the seats that people who walk keep (Open, Left)
            foreach ((double ride, double grows) in new[] { (2.0, 1.0), (3.2, 1.375), (4.4, 1.0) })
                foreach (int buses in new[] { 1, 2, 4 })
                    foreach ((int near, double slow) in new[] { (30, 1.0), (30, 1.25), (600, 1.25), (5143, 1.25) })
                    {
                        int wasCars = 0, nowCars = 0, wasWalk = 0, nowWalk = 0;
                        for (int seed = 0; seed < 14; seed++)
                        {
                            Morning Of(double hold) => new Morning { Walking = near, Far = 1172, Buses = buses, Ride = ride, Grows = grows, FarM = 3000.0, Slow = slow, LaterHold = hold }.Play(seed);
                            Morning was = Of(0.0), now = Of(Rides.ParkHold);
                            wasCars += was.ByCar;
                            nowCars += now.ByCar;
                            wasWalk += was.Walkers.Count;
                            nowWalk += now.Walkers.Count;
                        }
                        string what = FormattableString.Invariant($"ride {ride} h, {buses} bus(es), {near} people near the stop, learned {slow}: {wasCars / 14.0:F1} -> {nowCars / 14.0:F1} by car, {wasWalk / 14.0:F1} -> {nowWalk / 14.0:F1} walk");
                        check(nowWalk >= wasWalk * 0.99, W, "no fewer people walk to the bus: " + what);
                        check(buses == 1 ? nowCars == wasCars : near > 30 || nowCars >= wasCars + 5 * 14, W, "at the edge of town at least 5 more people a day come by car with two buses or more, and one bus is as before: " + what);
                    }
            // the hour itself: never earlier than without parking, never too late for the hill, and the first run keeps its hour
            string wrong = "";
            foreach (double ride in new[] { 0.5, 1.5, 2.2, 3.2, 4.4, 6.0 })
                foreach (double later in new[] { 1.0, 1.4, 2.0 })
                    for (double ready = 5.0; ready < 14.0; ready += 0.05)
                    {
                        Rides.RideTimes t = new Rides.RideTimes { UpMorning = ride, UpLater = ride * later, DownMorning = ride, DownLater = ride, Home = ride, Night = ride };
                        Rides.Day plain = Rides.DayOf(true, 9.0, 22.0, t, true), parks = plain, route;
                        parks.LaterHold = Rides.ParkHold;
                        route = SkiBusRouteRules.DayOf(parks, 2);
                        double a = Rides.LatestLeave(plain, t, ready), b = Rides.LatestLeave(parks, t, ready), first = Rides.LatestLeave(plain, t, plain.FirstLeave);
                        bool ok = b >= a && b <= ready + Rides.ParkHold + 1e-9 && (b == a || b + t.Up(b) <= plain.LastArrive + 1e-9) && (ready > first || b == a) && Rides.LatestLeave(route, t, ready) == Rides.LatestLeave(SkiBusRouteRules.DayOf(plain, 2), t, ready);
                        if (!ok && wrong == "")
                            wrong = FormattableString.Invariant($"ride {ride} x {later}, ready {ready:F2}: {a:F2}, with parking {b:F2}");
                    }
            check(wrong == "", W, "the latest hour at a station with parking: " + wrong);
            Rides.RideTimes two = new Rides.RideTimes { UpMorning = 2.0, UpLater = 2.0, DownMorning = 2.0, DownLater = 2.0, Home = 2.0, Night = 2.0 };
            Rides.Day day = Rides.DayOf(true, 9.0, 22.0, two, true);
            Rides.Order At(double hold, int aboard)
            {
                Rides.Day d = day;
                d.LaterHold = hold;
                return Rides.AtStop(d, two, 9.5, 1.25, new Rides.People { Seats = 80, Aboard = aboard });
            }
            // the plan of a day counts from the hour at which a later run leaves at the latest
            BusAnswer Told(double hold, double homeBy, bool behind, out double there)
            {
                Rides.Day d = day;
                d.LaterHold = hold;
                Plan.Offer run = Plan.OfferOf(d, two, 9.0, Plan.At.Stop, 9.0, 0.0, 0.0, 20);
                run = behind ? Plan.Behind(run, d, two, run.Latest) : run;
                there = Plan.Arrives(run, 9.0, 0.2);
                return Plan.Judge(run, 9.0, 0.2, homeBy, 22.0);
            }
            BusAnswer early = Told(0.0, 18.25, false, out double plain1), late = Told(Rides.ParkHold, 18.25, false, out double waits), free = Told(Rides.ParkHold, 24.0, false, out _);
            check(early == BusAnswer.Planned && late == BusAnswer.NoTimeHome && free == BusAnswer.Planned && Math.Abs(plain1 - 11.25) < 1e-9 && Math.Abs(waits - 13.75) < 1e-9, W,
                FormattableString.Invariant($"who must leave the hill at 14:00 is not told a run that may be there at {waits:F2}, without parking it is there at {plain1:F2}: {early}, {late}, {free}"));
            Told(Rides.ParkHold, 24.0, true, out double next);
            Told(0.0, 24.0, true, out double same);
            check(next >= waits && next <= day.LastArrive + 1e-9 && same == plain1, W, FormattableString.Invariant($"with the seat in the bus behind it he is there by {next:F2}, and nothing changes without parking: {same:F2}"));
            // all buses at the stop are full, and the next one comes down at 08:15, before the one that loads leaves at 09:00 at the latest
            Plan.Offer Down(double hold)
            {
                Rides.Day d = day;
                d.LaterHold = hold;
                return Plan.Behind(Plan.OfferOf(d, two, 8.0, Plan.At.Down, 7.0, 0.25, 0.0, 80), d, two, 9.0);
            }
            check(Math.Abs(Plan.Arrives(Down(Rides.ParkHold), 8.0, 0.2) - 13.75) < 1e-9 && Down(0.0).Goes == 0.0 && Plan.Behind(Down(Rides.ParkHold), day, two, 5.0).Goes == Down(Rides.ParkHold).Goes, W,
                FormattableString.Invariant($"the stand of a bus that comes down begins when the full one has left: there by {Plan.Arrives(Down(Rides.ParkHold), 8.0, 0.2):F2}"));
            // a load at 07:00, before the first run's hour of 07:30, and one at 08:00 after it
            double AfterLoad(double loaded, double stands)
            {
                Rides.Day d = day;
                d.LaterHold = Rides.ParkHold;
                d.FirstBy = Rides.FirstAfterLoad(d, two, loaded);
                return Rides.LatestLeave(d, two, loaded + stands + Rides.MinStand);
            }
            double firstBy = Rides.LatestLeave(day, two, day.FirstLeave), just = firstBy - 0.1;
            check(Math.Abs(AfterLoad(just, 0.0) - (just + Rides.MinStand + Rides.MaxHold)) < 1e-9 && AfterLoad(just, 0.5) > just + 0.5 + Rides.MinStand + Rides.MaxHold && AfterLoad(firstBy + 0.1, 0.0) > firstBy + 0.1 + Rides.MinStand + Rides.MaxHold, W,
                "after a load before the first run's hour, the bus that stands there waits no longer than a first run");
            check(At(0.0, 5) == Rides.Order.Go && At(Rides.ParkHold, 5) == Rides.Order.Hold && At(Rides.ParkHold, 80) == Rides.Order.Go && At(Rides.ParkHold, 0) == Rides.Order.Go, W,
                "a later run with parking waits for its hour while nobody is on the way, and leaves at once when it is full");
        }

        /// <summary>A station in the crowd and one at the edge of town, day after day. Half of the far homes are nearer to the crowded one.</summary>
        private static void TwoStations(Func<bool, string, string, bool> check)
        {
            foreach ((int near, int buses, bool expect) in new[] { (5143, 4, true), (5143, 1, true), (600, 1, true), (600, 4, false), (300, 4, false), (100, 2, false) })
                foreach (double noWay in new[] { 0.0, 0.5 })
                {
                    const int Days = 12, Cities = 6;
                    int changes = 0, fullDays = 0, before = 0, after = 0;
                    for (int city = 0; city < Cities; city++)
                    {
                        bool full = false;
                        for (int day = 0; day < Days; day++)
                        {
                            Morning Play(int walking, int far, int its, int seed) => new Morning { Walking = walking, Far = far, Buses = its, NoWay = noWay }.Play(city * 1000 + day * 10 + seed);
                            Morning crowd = Play(near, full ? 0 : 1300, buses, 0), edge = Play(20, full ? 2600 : 1300, 2, 1);
                            fullDays += full ? 1 : 0;
                            if (day == 0)
                                before += crowd.ByCar + edge.ByCar;
                            if (day == Days - 1)
                                after += crowd.ByCar + edge.ByCar;
                            bool next = Park.IsFull(full, crowd.NoSeat.Count, crowd.ByCar);
                            changes += next != full ? 1 : 0;
                            full = next;
                            check(!Park.IsFull(false, edge.NoSeat.Count, edge.ByCar), W, "the station at the edge of town is never full for cars");
                        }
                    }
                    string what = $"{near} people near the stop, {buses} bus(es), {noWay:P0} cannot drive to the hill: full on {fullDays} of {Days * Cities} days, {changes} changes, {before / (double)Cities:F1} cars on the first day and {after / (double)Cities:F1} on the last";
                    check(expect ? (near > 1000 ? changes == Cities : changes <= 3 * Cities) && fullDays > Days * Cities * 3 / 4 : fullDays == 0, W, what);
                    check(!expect || after > before, W, "more cars when they go past the full station: " + what);
                }
        }

        /// <summary>Two mornings with the same people, one of them with nobody who chooses the bus. Everybody else has the same ride in both.</summary>
        private static void ChooserMorning(Func<bool, string, string, bool> check)
        {
            int walkers = 0, lost = 0, others = 0, lostOthers = 0, lostDrivers = 0, own = 0, lostOwn = 0, full = 0, lostFull = 0;
            bool twice = false;
            string worst = "";
            foreach ((int walking, int far) in new[] { (5143, 2597), (600, 2597), (300, 2597), (100, 2597), (40, 2597), (0, 920) })
                for (int buses = 1; buses <= 4; buses++)
                    foreach (double noWay in new[] { 0.0, 0.05, 0.5 })
                        foreach (double part in new[] { 1.0, 1.0 / Park.FamilyShare })   // the rules, and every household
                            for (int seed = 0; seed < (walking > 1000 ? 4 : 40); seed++)   // many: a seat is lost in 1 of 1,000 mornings
                            {
                                Morning Play(double of) => new Morning { Walking = walking, Far = far, Buses = buses, Part = of, NoWay = noWay, Spaces = seed % 2 == 0 ? 300 : 30, Hill = seed % 4 < 2 ? 634 : 60 }.Play(seed);
                                Morning without = Play(0.0), with = Play(part);
                                if (with.Hill < 634)
                                {
                                    full += without.Walkers.Count + without.Others.Count + without.Own.Count;
                                    lostFull += without.Walkers.Count(who => !with.Walkers.Contains(who)) + without.Others.Count(who => !with.Others.Contains(who)) +
                                                without.Own.Count(who => !with.Own.Contains(who) && !with.ByBus.Contains(who));
                                    twice |= with.Twice;
                                    continue;
                                }
                                int before = lost + lostOthers + lostDrivers;
                                walkers += without.Walkers.Count;
                                others += without.Others.Count;
                                foreach (int who in without.Walkers)
                                    lost += with.Walkers.Contains(who) ? 0 : 1;
                                foreach (int who in without.Others)
                                    if (!with.Others.Contains(who))
                                    {
                                        lostOthers += who < 1000000 ? 1 : 0;
                                        lostDrivers += who < 1000000 ? 0 : 1;
                                    }
                                own += without.Own.Count;
                                foreach (int who in without.Own)
                                    lostOwn += with.Own.Contains(who) || with.ByBus.Contains(who) ? 0 : 1;
                                twice |= with.Twice || without.Chose > 0;
                                if (lost + lostOthers + lostDrivers > before)
                                    worst = $", last with {walking} people near the stop, {buses} buses, part {part:F0}, seed {seed}";
                            }
            check(walkers > 10000 && lost == 0, W, $"{lost} of {walkers} people who walk to the stop lose their seat to somebody who chose the bus{worst}");
            check(others > 1000 && lostOthers == 0 && lostDrivers == 0, W, $"{lostOthers} people who cannot drive to the hill and {lostDrivers} drivers to the hill lose theirs, of {others}{worst}");
            check(own > 10000 && lostOwn == 0, W, $"{lostOwn} of {own} people who go to the hill by another way stay at home because of somebody who chose the bus");
            // a hill with 60 places fills up in any case. Half of what is left stays for the others
            check(full > 10000 && lostFull < full * 0.015, W, $"at a hill with 60 places, {lostFull} of {full} people find no place because of somebody who chose the bus");
            check(!twice, W, "nobody of a household twice, and nobody chooses the bus with a share of 0");

            double Chose(int walking, int far, int buses)
            {
                double sum = 0.0;
                for (int seed = 0; seed < 20; seed++)
                    sum += new Morning { Walking = walking, Far = far, Buses = buses }.Play(seed).Chose;
                return sum / 20.0;
            }
            void Cars(int walking, int far, int buses, double least, double most, string what)
            {
                double cars = Chose(walking, far, buses);
                check(cars >= least && cars <= most, W, $"{what}, {buses} bus(es): {cars:F1} cars a day, expected {least} to {most}");
            }
            Cars(5143, 2597, 1, 0, 0, "a station in the middle of 5,143 people (bridgeParkRide1)");
            Cars(5143, 2597, 4, 0, 0, "a station in the middle of 5,143 people (bridgeParkRide1)");
            Cars(100, 2597, 1, 15, 30, "the same homes with a car trip, and 100 people near the station");
            Cars(100, 2597, 4, 33, 50, "the same homes with a car trip, and 100 people near the station");
            Cars(0, 920, 1, 5, 12, "400 homes and nobody near the station");
            Cars(0, 920, 4, 10, 20, "400 homes and nobody near the station");
        }
    }
}
