// Park and ride at a Ski Bus Station: the homes that are asked, the cars that still have room, and the smaller circle of the parking census.

using System;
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
    }
}
