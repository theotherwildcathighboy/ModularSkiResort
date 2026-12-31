// Park and ride at a Ski Bus Station: which drivers park there, the homes that are asked, the cars that still have room, and the smaller circle of the
// parking census.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Park = SkiResortMod.Systems.SkiBusParkRules;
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
            check(Enum.GetValues(typeof(BusAnswer)).Length == Enum.GetValues(typeof(CarAnswer)).Length - 4, W, "a new answer of a bus guest needs one for a driver too");
            for (int i = 0; i < (int)BusAnswer.Count; i++)
                check(Park.Of((BusAnswer)i).ToString() == (i == (int)BusAnswer.ChildAlone ? "Child" : ((BusAnswer)i).ToString()), W, $"the driver's answer for {(BusAnswer)i}: {Park.Of((BusAnswer)i)}");
            check(Park.Replaces(CarAnswer.NoSpace, CarAnswer.NotToday) && !Park.Replaces(CarAnswer.AllTheWay, CarAnswer.NoCar) && Park.Replaces(CarAnswer.NoSpace, CarAnswer.Early) &&
                  !Park.Replaces(CarAnswer.OneGoes, CarAnswer.Planned), W, "the last test counts, and to want a later run is not an end");
            var people = new int[(int)CarAnswer.Count];
            check(Park.Why(people, 0) == "nobody" && Park.Why(people, 7) == "7 not looked at", W, "nobody lives there, or no bus was still to come");
            people[(int)CarAnswer.AllTheWay] = 900;
            people[(int)CarAnswer.NoCar] = 40;
            people[(int)CarAnswer.Away] = 5;
            people[(int)CarAnswer.Busy] = 2;
            people[(int)CarAnswer.NoSpace] = 3;
            check(Park.Why(people, 960) == "900 can drive to the hill, 40 no car, 7 not free (5 not at home, 2 busy), 3 no parking space left, 10 not looked at", W, "the reasons: " + Park.Why(people, 960));

            check(Park.DriveM > SkiBusPlanRules.WalkM && Park.CarAtStopM >= Park.SpacesM, W, "who drives lives farther away than who walks");
        }

        /// <summary>A driver who lives 6 km from his lodge and 1 km from a station with room, and whose household is among those who park.</summary>
        private static Park.Driver Good => new Park.Driver { LodgeM = 6000f, StationM = 1000f, Bus = BusAnswer.Planned, Spaces = 5, Seats = 5, Roll = 0.0 };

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
            Is(With(d => { d.Roll = Park.ParkShare; return d; }), DriverAnswer.ToHill, "the others drive to the hill while its lots have room");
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
                bool parks = Park.DayRoll(home, 700) < Park.ParkShare, rides = SkiBusPlanRules.DayRoll(home, 700) < Park.ParkShare;
                today += parks ? 1 : 0;
                bus += rides ? 1 : 0;
                both += parks && Park.DayRoll(home, 701) < Park.ParkShare ? 1 : 0;
                linked += parks && rides ? 1 : 0;
            }
            check(Math.Abs(today / (double)Homes - Park.ParkShare) < 0.01, W, $"{today} of {Homes} households are among the third");
            check(Math.Abs(both / (double)today - Park.ParkShare) < 0.02, W, $"{both} of these {today} again on the next day");
            check(Math.Abs(linked / (double)bus - Park.ParkShare) < 0.02, W, $"{linked} of the {bus} households that would go by bus");

            var people = new int[(int)DriverAnswer.Count];
            check(Park.Drivers(people) == "0 drivers to the hill were looked at: 0 chosen", W, "no drivers: " + Park.Drivers(people));
            for (int i = 0; i < people.Length; i++)
                people[i] = 1;
            check(Park.Drivers(people).StartsWith("12 drivers", StringComparison.Ordinal) && Park.Drivers(people).Split(',').Length == people.Length, W, "each test has its words: " + Park.Drivers(people));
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
    }
}
