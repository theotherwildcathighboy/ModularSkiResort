// Park and ride at a Ski Bus Station. The rest of the day is a bus guest's (SkiBusPlanRules), with the drive in place of the walk to the stop.
// - Judge / DriverAnswer: a driver who already goes skiing today. Some of those who live far from the hill park at the station.
// - CarAnswer, IsAsked: the homes from where nobody can drive to the hill today. How far each person there got, for the log.
// One person per car and household: the guests get off the evening bus one by one, and the game would send the family of the driver home on foot.
// Pure file: System only, Burst-safe (tests/ResortBatch SkiBusParkTests).
// Engine notes: EngineNotes/SkiCoachSystem.md

using System;
using System.Text;

namespace SkiResortMod.Systems
{
    /// <summary>What came of one person who would have to drive to a station today. In the order of the tests: the log counts each person once, at the last one
    /// that he reached (SkiBusParkRules.Replaces).</summary>
    public enum CarAnswer : byte
    {
        AllTheWay = 0,   // a road lodge is within the longest trip in Options and has a parking space: he does not need the bus
        OneGoes = 1,     // another one of the household goes today
        Child = 2,
        NoCar = 3,       // no car of his own is parked within a walk, the household has no free one, or his bicycle is away
        NearLodge = 4,   // a lodge with a road is within a walk
        Away = 5,
        Asleep = 6,
        Duty = 7,
        Busy = 8,
        NotToday = 9,    // the household does not want to ski today
        NoTimeUp = 10,
        NoTimeHome = 11,
        NoSpace = 12,    // no parking space is left near the station
        NoSeat = 13,
        NoRoom = 14,     // the ski area is full
        Early = 15,      // wants a later run
        Planned = 16,
        Count = 17,
    }

    /// <summary>What came of one driver on the way to a ski day, at the station nearest his home. In the order of the tests.</summary>
    public enum DriverAnswer : byte
    {
        Near = 0,        // lives at most FromLodgeM from his lodge
        Walks = 1,       // lives within the walk of a stop
        NotOnWay = 2,    // the station is not near enough to his home (OnWayShare)
        OneGoes = 3,     // another one of the household drives to a station today
        CarAway = 4,     // the car that he keeps stands too far from where he is
        NoTimeUp = 5,
        NoTimeHome = 6,
        Early = 7,       // no bus leaves soon after he could be there
        NoSpace = 8,
        NoSeat = 9,      // no free seat, or people who walk to the stop want it
        ToHill = 10,     // could park here, and is not among the ParkShare
        Parks = 11,
        Count = 12,
    }

    public static class SkiBusParkRules
    {
        /// <summary>Drivers who live farther than this (m, straight line) from their lodge may park at a station. To be tuned.</summary>
        public const float FromLodgeM = 3000f;

        /// <summary>The way to the station is less than this part of the way to the lodge.</summary>
        public const float OnWayShare = 0.5f;

        /// <summary>This part of the drivers who could park at a station do it while the lots at the hill have room. With full lots all of them do. To be tuned.</summary>
        public const double ParkShare = 1.0 / 3.0;

        /// <summary>Hours from the decision at home to the stop, by car: to leave the house and to walk at both ends, and a km of straight line on the road.
        /// Measured in one city for 48 drivers to the hill. The learned time of a car trip does not fit: it holds the people whose car stayed at home.</summary>
        public const double SetOutHours = 1.3, HoursPerKm = 0.25;

        public static double DriveHours(double meters) => SetOutHours + Math.Max(0.0, meters) / 1000.0 * HoursPerKm;

        /// <summary>One roll per household and game day, by the same saved key as the wish for a day by bus (SkiBusPlanRules.DayRoll), and not equal to it.</summary>
        public static double DayRoll(ulong household, int dayKey)
            => SkiDayRules.UnitOf(SkiDayRules.Mix64(SkiDayRules.Mix64(household ^ DaySalt) ^ (uint)dayKey));

        private const ulong DaySalt = 0x534B495041524B31UL;   // "SKIPARK1"

        /// <summary>A driver who goes skiing today, and the next bus of the station nearest his home.</summary>
        public struct Driver
        {
            public float LodgeM, StationM;     // from his home, straight lines
            public bool Walks, OneGoes, CarAway;
            public bool LotsFull;              // no lodge in reach has a parking space
            public BusAnswer Bus;              // SkiBusPlanRules.Judge
            public int Spaces, Seats;          // for one more driver (Room, SeatsLeft)
            public double Roll;                // DayRoll
        }

        /// <summary>Does he park at the station? Whatever the answer is, he goes skiing: all but Parks travel as they would without the station.</summary>
        public static DriverAnswer Judge(in Driver d)
        {
            if (!(d.LodgeM > FromLodgeM))
                return DriverAnswer.Near;
            if (d.Walks)
                return DriverAnswer.Walks;
            if (!(d.StationM < d.LodgeM * OnWayShare))
                return DriverAnswer.NotOnWay;
            if (d.OneGoes)
                return DriverAnswer.OneGoes;
            if (d.CarAway)
                return DriverAnswer.CarAway;
            switch (d.Bus)
            {
                case BusAnswer.NoTimeUp: return DriverAnswer.NoTimeUp;
                case BusAnswer.NoTimeHome: return DriverAnswer.NoTimeHome;
                case BusAnswer.Early: return DriverAnswer.Early;
            }
            if (d.Spaces <= 0)
                return DriverAnswer.NoSpace;
            if (d.Bus != BusAnswer.Planned || d.Seats <= 0)
                return DriverAnswer.NoSeat;
            return d.LotsFull || d.Roll < ParkShare ? DriverAnswer.Parks : DriverAnswer.ToHill;
        }

        /// <summary>The seats for drivers: those that the people who walk to the stops of this bus leave free. <paramref name="walkers"/>: how many of them want
        /// a ride and have none yet. Below 0: not all homes are asked yet, so no seat.</summary>
        public static int SeatsLeft(int seats, int walkers) => walkers < 0 ? 0 : Math.Max(0, seats - walkers);

        private static readonly string[] s_Drivers =
        {
            "live near the hill", "live within the walk of a stop", "for whom the station is not on the way", "with another driver of the household here", "whose car stands elsewhere", "too late for the bus",
            "not home in time for bed or work", "with no bus at that hour", "without a parking space here", "without a seat", "drove to the hill all the same", "chosen",
        };

        /// <summary>For the log: what came of the drivers. <paramref name="count"/>: by DriverAnswer.</summary>
        public static string Drivers(int[] count)
        {
            var text = new StringBuilder();
            int looked = 0;
            for (int i = 0; i < (int)DriverAnswer.Count; i++)
            {
                looked += count[i];
                if (count[i] > 0 || i == (int)DriverAnswer.Parks)
                    text.Append(text.Length > 0 ? ", " : "").Append(count[i]).Append(' ').Append(s_Drivers[i]);
            }
            return looked + " drivers to the hill were looked at: " + text;
        }

        private static readonly string[] s_Why =
        {
            "can drive to the hill", "with somebody of the household who goes", "children", "no car", "a lodge is within a walk", "not at home", "asleep", "work or school", "busy",
            "no wish to ski today", "too late for the bus", "not home in time for bed or work", "no parking space left", "no seat up or home", "no room at the ski area",
            "wanted a later run", "planned",
        };

        /// <summary>The answer of a bus guest, for one who drives to the bus.</summary>
        public static CarAnswer Of(BusAnswer answer)
        {
            switch (answer)
            {
                case BusAnswer.Away: return CarAnswer.Away;
                case BusAnswer.NearLodge: return CarAnswer.NearLodge;
                case BusAnswer.Asleep: return CarAnswer.Asleep;
                case BusAnswer.Duty: return CarAnswer.Duty;
                case BusAnswer.Busy: return CarAnswer.Busy;
                case BusAnswer.NotToday: return CarAnswer.NotToday;
                case BusAnswer.NoTimeUp: return CarAnswer.NoTimeUp;
                case BusAnswer.NoTimeHome: return CarAnswer.NoTimeHome;
                case BusAnswer.NoSeat: return CarAnswer.NoSeat;
                case BusAnswer.NoRoom: return CarAnswer.NoRoom;
                case BusAnswer.Early: return CarAnswer.Early;
                case BusAnswer.Planned: return CarAnswer.Planned;
                default: return CarAnswer.Child;
            }
        }

        /// <summary>As for those who walk (SkiBusPlanRules.Replaces): to want a later run is not an end.</summary>
        public static bool Replaces(CarAnswer now, CarAnswer before) => now >= before || before == CarAnswer.Early;

        /// <summary>For the log: how many people the tests stopped, and at which one. <paramref name="count"/>: by CarAnswer. <paramref name="living"/>: the people in
        /// the homes that are asked today.</summary>
        public static string Why(int[] count, int living)
        {
            var text = new StringBuilder();
            void Add(int people, string why)
            {
                if (people > 0)
                    text.Append(text.Length > 0 ? ", " : "").Append(people).Append(' ').Append(why);
            }
            int looked = 0;
            for (int i = 0; i < (int)CarAnswer.Count; i++)
            {
                looked += count[i];
                if (i == (int)CarAnswer.Away)
                {
                    int notFree = 0;
                    var parts = new StringBuilder();
                    for (int k = i; k <= (int)CarAnswer.Busy; k++)
                    {
                        notFree += count[k];
                        if (count[k] > 0)
                            parts.Append(parts.Length > 0 ? ", " : "").Append(count[k]).Append(' ').Append(s_Why[k]);
                    }
                    Add(notFree, "not free (" + parts + ")");
                }
                if (i < (int)CarAnswer.Away || i > (int)CarAnswer.Busy)
                    Add(count[i], s_Why[i]);
            }
            Add(living - looked, "not looked at");
            return text.Length > 0 ? text.ToString() : "nobody";
        }

        /// <summary>The game's own parking spaces within this straight distance (m) of a station count. hubRules.ts RULE_DIST_M.busParking is its
        /// mirror (test-hub-rules T-units.3).</summary>
        public const float SpacesM = 150f;

        /// <summary>People up to this far (m) from a station who cannot drive to the hill drive there. Who lives within SkiBusPlanRules.WalkM of a stop walks.</summary>
        public const float DriveM = 3000f;

        /// <summary>After a load: a parked car this near (m) to a stop brought its keeper to the bus. Wider than SpacesM, because the game parks him
        /// farther away when the near spaces are taken.</summary>
        public const float CarAtStopM = SkiParkingRules.RadiusM;

        /// <summary>At most this many buildings per station and day are asked. The parking spaces and the seats are gone long before.</summary>
        public const int MostHomes = 400;

        /// <summary>Of <paramref name="found"/> buildings around a station, is this one asked today? At most MostHomes of them, spread evenly over the
        /// list and others the next day.</summary>
        public static bool IsAsked(int index, int found, int day)
        {
            if (index < 0 || index >= found)
                return false;
            if (found <= MostHomes)
                return true;
            long from = (long)index + (day % found + found) % found;
            return (from + 1) * MostHomes / found != from * MostHomes / found;
        }

        /// <summary>The cars that may still set out. <paramref name="coming"/>: the guests of the station who drive and are not at the hill yet. Those among
        /// them who have parked count twice, so a car too few is sent and never one too many.</summary>
        public static int Room(int spaces, int parked, int coming) => SkiDayRules.CarRoom(spaces, parked, coming);
    }
}
