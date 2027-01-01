// Park and ride at a Ski Bus Station. The rest of the day is a bus guest's (SkiBusPlanRules), with the drive in place of the walk to the stop.
// - Judge / DriverAnswer: a driver who already goes skiing today. Some of those who live far from the hill park at the station.
// - Chooses, MayAsk, Left, GetsOn, ChoseBus: people who could drive to the hill and would rather take the bus. They get only what everybody else leaves.
// - CarAnswer, IsAsked: the homes that are asked. How far each person there got, for the log. IsFull, IsBetter: at which station.
// One person per car and household: the guests get off the evening bus one by one, and the game would send the family of the driver home on foot.
// Pure file: System only, Burst-safe (tests/ResortBatch SkiBusParkTests).
// Engine notes: EngineNotes/SkiCoachSystem.md

using System;
using System.Collections.Generic;
using System.Text;

namespace SkiResortMod.Systems
{
    /// <summary>Who comes to a station by car. In this order they get seats and parking spaces, after the people who walk to a stop.</summary>
    public enum CarGuest : byte
    {
        None = 0,        // he walks, or comes another way
        NoWay = 1,       // cannot drive to the hill today
        Driver = 2,      // was on his way to the hill by car
        Chooses = 3,     // could drive to the hill and would rather take the bus
        Loaded = 4,      // of the save: nobody knows any more
        Count = 5,
    }

    /// <summary>What came of one person who would drive to a station today. In the order of the tests: the log counts each person once, at the last one
    /// that he reached (SkiBusParkRules.Replaces). Memory only.</summary>
    public enum CarAnswer : byte
    {
        NoneOwned = 0,   // the household has no car
        AllTheWay = 1,   // a road lodge is within the longest trip in Options and has a parking space, and the household does not choose the bus today
        Family = 2,      // the same, in a household with children
        NotOnWay = 3,    // the same, and the station is not near enough (OnWayShare)
        OneGoes = 4,     // another one of the household goes today
        Child = 5,
        NoCar = 6,       // the household has one, and he cannot use it now: another one of them keeps it, it stands too far away, or his bicycle is away
        NearLodge = 7,   // a lodge with a road is within a walk
        Away = 8,
        Asleep = 9,
        Duty = 10,
        Busy = 11,
        NotToday = 12,   // the household does not want to ski today
        NoTimeUp = 13,
        NoTimeHome = 14,
        NoSpace = 15,    // no parking space is left near the station
        NoSeat = 16,
        NoRoom = 17,     // the ski area is full
        Early = 18,      // wants a later run
        Planned = 19,
        Count = 20,
    }

    /// <summary>What came of one driver on the way to a ski day, at his station (SkiBusParkRules.IsBetter). In the order of the tests.</summary>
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
        ToHill = 10,     // could park here, and is not among the Share of today
        Family = 11,     // the same, in a household with children
        Parks = 12,
        Count = 13,
    }

    public static class SkiBusParkRules
    {
        /// <summary>Drivers who live farther than this (m, straight line) from their lodge may park at a station. To be tuned.</summary>
        public const float FromLodgeM = 3000f;

        /// <summary>The way to the station is less than this part of the way to the lodge.</summary>
        public const float OnWayShare = 0.5f;

        /// <summary>The part of the households that take the bus on a day when they could also drive to the hill: one person, two or more without children, with children. To be tuned.</summary>
        public const double AloneShare = 1.0 / 2.0, TogetherShare = 1.0 / 3.0, FamilyShare = 1.0 / 4.0;

        /// <summary>Of this household. It holds for who chooses the bus, and for the drivers to the hill while its lots have room. <paramref name="children"/>: one of them has the game's age
        /// Child. Teens do not count: they ski and carry their things like adults.</summary>
        public static double Share(int people, bool children) => children ? FamilyShare : people <= 1 ? AloneShare : TogetherShare;

        /// <summary>Hours from the decision at home to the stop, by car: to leave the house and to walk at both ends, and a km of straight line on the road.
        /// Measured in one city for 48 drivers to the hill. The learned time of a car trip does not fit: it holds the people whose car stayed at home.</summary>
        public const double SetOutHours = 1.3, HoursPerKm = 0.25;

        public static double DriveHours(double meters) => SetOutHours + Math.Max(0.0, meters) / 1000.0 * HoursPerKm;

        /// <summary>People set out for one station so early that the way may take so many times DriveHours, from 1 on. Never much more: people are told a run less than three hours ahead (SkiBusRideRules.ParkHold), so each
        /// half hour takes away many of those who can come at all. Who misses the bus has only lost a drive.</summary>
        public const double MostSlow = 1.25;

        /// <summary>The hours that they set out sooner for it. Only for that: for the way home and for the wish to ski the way takes DriveHours, because nobody misses a bus then.</summary>
        public static double Spare(double meters, double slow) => DriveHours(meters) * (slow - 1.0);

        private const double LateStep = 0.1, InTimeStep = 0.03;

        /// <summary>A guest came by car when no bus was left (<paramref name="missed"/>), and he needed longer than he was given. Who needed longer and still got on was early enough.
        /// <paramref name="hours"/>: from his decision to the stop.</summary>
        public static bool IsLate(double slow, double meters, double hours, bool missed) => missed && hours > slow * DriveHours(meters);

        /// <summary><paramref name="slow"/> after one guest who came by car. The steps are fixed, so it does not matter how late somebody is. It stays where about 1 in 4 is late, and a few
        /// who always need much longer do not hold it up.</summary>
        public static double LearnDrive(double slow, bool late) => Math.Max(1.0, Math.Min(MostSlow, late ? slow + LateStep : slow - InTimeStep));

        /// <summary>After a day on which nobody was late, also when nobody came by car. With long ways only the near homes can still set out, or none, and a few guests a day teach little.</summary>
        public static double ForgetDrive(double slow) => 1.0 + (slow - 1.0) / 2.0;

        /// <summary>One roll per household and game day, by the same saved key as the wish for a day by bus (SkiBusPlanRules.DayRoll), and not equal to it.</summary>
        public static double DayRoll(ulong household, int dayKey)
            => SkiDayRules.UnitOf(SkiDayRules.Mix64(SkiDayRules.Mix64(household ^ DaySalt) ^ (uint)dayKey));

        private const ulong DaySalt = 0x534B495041524B31UL;   // "SKIPARK1"

        /// <summary>One roll per household and game day, independent of DayRoll and of SkiBusPlanRules.DayRoll.</summary>
        public static double ChooseRoll(ulong household, int dayKey)
            => SkiDayRules.UnitOf(SkiDayRules.Mix64(SkiDayRules.Mix64(household ^ ChooseSalt) ^ (uint)dayKey));

        private const ulong ChooseSalt = 0x534B495041524B32UL;   // "SKIPARK2"

        /// <summary>A household that can drive to a lodge <paramref name="lodgeM"/> away. Planned: ask them, they go when they want to ski today. Else nobody there is asked.</summary>
        public static CarAnswer Chooses(float lodgeM, float stationM, double roll, int people, bool children)
            => !(stationM < lodgeM * OnWayShare) ? CarAnswer.NotOnWay : roll < Share(people, children) ? CarAnswer.Planned : children ? CarAnswer.Family : CarAnswer.AllTheWay;

        /// <summary>May somebody of this household drive to a station now? It keeps nobody from a ski day by another way, before or after. Planned: ask them.
        /// <paramref name="oneSent"/>: by a station, or as a pass holder, one of them has gone today. <paramref name="skis"/>: one of them has a ski day today, and may use the car.
        /// <paramref name="ownPlans"/>: a tourist party goes together, and the days of a season pass are planned. These choose no bus.</summary>
        public static CarAnswer MayAsk(CarGuest who, bool oneSent, bool skis, bool ownPlans)
            => oneSent || who == CarGuest.Chooses && skis ? CarAnswer.OneGoes : who == CarGuest.Chooses && ownPlans ? CarAnswer.AllTheWay : CarAnswer.Planned;

        /// <summary>The seats, parking spaces or places at the hill for one more who chooses the bus: half of what the others leave. The other half stays for the drivers to the hill, who decide at any time.
        /// <paramref name="free"/>: now. <paramref name="kept"/>: for the people who go first and want one, or may still want one today. Below 0: not all of them are
        /// known yet. <paramref name="held"/>: what those who chose the bus have already.</summary>
        public static int Left(int free, int kept, int held) => kept < 0 ? 0 : Math.Max(0, (Math.Max(0, free - kept) + held) / 2 - held);

        /// <summary>The places at the hill that the people of one bus may still need today. <paramref name="want"/>: who wants a ride now or may want one later.
        /// <paramref name="canTake"/>: how many the bus may still take today. The others come another way or not at all, and keep no place.</summary>
        public static int Places(int want, int canTake) => Math.Min(want, Math.Max(0, canTake));

        /// <summary>The seats from which Left takes. A bus waits for its first guest and leaves a while after him. Who chose the bus may be that guest only when nobody who goes first may still
        /// want a bus today: it would leave without them, and a spare bus is no help so close to the last run of the day. Until then only the free seats of the buses that have guests already count.
        /// <paramref name="seats"/>: free on all buses of this run. <paramref name="guests"/>: of these buses, aboard, at the stop or on the way there. <paramref name="busSeats"/>: of one bus.
        /// <paramref name="anyTime"/>: who goes first and may want a ride at any time today, below 0: not known.</summary>
        public static int Open(int seats, int guests, int busSeats, int anyTime)
            => anyTime == 0 ? seats : anyTime < 0 || guests <= 0 || busSeats <= 0 ? 0 : Math.Min(seats, (busSeats - guests % busSeats) % busSeats);

        /// <summary>At the bus, when a bus is missing and not all find a seat: who chose the bus gets on when every other guest who waits there has a seat.</summary>
        public static bool GetsOn(int seatsLeft, int othersWaiting) => seatsLeft > othersWaiting;

        /// <summary>A driver who goes skiing today, and the next bus of his station (IsBetter).</summary>
        public struct Driver
        {
            public float LodgeM, StationM;     // from his home, straight lines
            public bool Walks, OneGoes, CarAway;
            public bool LotsFull;              // no lodge in reach has a parking space
            public BusAnswer Bus;              // SkiBusPlanRules.Judge
            public int Spaces, Seats;          // for one more driver (Room, SeatsLeft)
            public double Roll;                // DayRoll
            public int People;                 // in his household
            public bool Children;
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
            return d.LotsFull || d.Roll < Share(d.People, d.Children) ? DriverAnswer.Parks : d.Children ? DriverAnswer.Family : DriverAnswer.ToHill;
        }

        /// <summary>The seats for drivers: those that the people who walk to the stops of this bus, or cannot drive to the hill, leave free. <paramref name="first"/>: how many of
        /// them want a ride and have none yet. Below 0: not all homes are asked yet, so no seat.</summary>
        public static int SeatsLeft(int seats, int first) => first < 0 ? 0 : Math.Max(0, seats - first);

        private static readonly string[] s_Drivers =
        {
            "live near the hill", "live within the walk of a stop", "for whom the station is not on the way", "with another driver of the household here", "whose car stands elsewhere", "too late for the bus",
            "not home in time for bed or work", "with no bus at that hour", "without a parking space here", "without a seat", "drove to the hill all the same", "of families who drive themselves", "chosen",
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

        private static readonly string[] s_Guests = { "", "cannot drive to the hill", "were on their way to the hill", "could drive to the hill and chose the bus", "came before the load" };

        /// <summary>For the log: the people who came by car. Both lists by CarGuest: who set out, and who of them parked near the station and arrived at the hill.</summary>
        public static string Guests(int[] setOut, int[] arrived)
        {
            var text = new StringBuilder();
            int all = 0, there = 0;
            for (int i = (int)CarGuest.NoWay; i < (int)CarGuest.Count; i++)
            {
                all += setOut[i];
                there += arrived[i];
                if (i != (int)CarGuest.Loaded || setOut[i] + arrived[i] > 0)
                    text.Append(text.Length > 0 ? ", " : "").Append(arrived[i]).Append(" of ").Append(setOut[i]).Append(' ').Append(s_Guests[i]);
            }
            return there + " of " + all + " who set out by car parked near the station and arrived at the hill: " + text;
        }

        private static readonly string[] s_Why =
        {
            "in households without a car", "can drive to the hill", "in families who drive themselves", "can drive to the hill, and the station is not on the way", "with somebody of the household who goes", "children", "whose car is in use or stands elsewhere", "a lodge is within a walk", "not at home", "asleep", "work or school", "busy",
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

        /// <summary>A family without a seat does not make a station full.</summary>
        private const int FewWithoutSeat = 4;

        /// <summary>Is a station full for cars after this day? The people who walk to the stops of its bus go first, and more of them found no seat than people came by car. So it does not matter
        /// how many came by car: the others would have missed their seats in any case. It is open again only when none is missing, so a few people more or less change nothing.
        /// <paramref name="was"/>: it was full before. <paramref name="canTake"/>: while the day still goes on, how many people later runs can take. One bus that stands full can come back.</summary>
        public static bool IsFull(bool was, int walkersWithoutSeat, int byCar, int canTake = 0) => walkersWithoutSeat > byCar + Math.Max(0, canTake) + (was ? 0 : FewWithoutSeat);

        /// <summary>People who drive go to the nearest station that is not full. Without one they stay with the nearest. Start with an infinite distance and full.</summary>
        public static bool IsBetter(float meters, bool full, float bestM, bool bestFull) => full != bestFull ? bestFull : meters < bestM;

        /// <summary>The game's own parking spaces within this straight distance (m) of a station count. hubRules.ts RULE_DIST_M.busParking is its
        /// mirror (test-hub-rules T-units.3).</summary>
        public const float SpacesM = 150f;

        /// <summary>People up to this far (m) from a station who cannot drive to the hill drive there. Who lives within SkiBusPlanRules.WalkM of a stop walks.</summary>
        public const float DriveM = 3000f;

        /// <summary>After a load: a parked car this near (m) to a stop brought its keeper to the bus. Wider than SpacesM, because the game parks him
        /// farther away when the near spaces are taken.</summary>
        public const float CarAtStopM = SkiParkingRules.RadiusM;

        /// <summary>At most this many buildings per station and day are asked. The parking spaces and the seats are gone long before. First its own homes, then those that come
        /// past a full station.</summary>
        public const int MostHomes = 400;

        /// <summary>Of <paramref name="found"/> buildings around a station, is this one asked today? At most <paramref name="most"/> of them, spread evenly over the
        /// list and others the next day.</summary>
        public static bool IsAsked(int index, int found, int day, int most = MostHomes)
        {
            if (index < 0 || index >= found)
                return false;
            if (found <= most)
                return true;
            long from = (long)index + (day % found + found) % found;
            return (from + 1) * most / found != from * most / found;
        }

        /// <summary>The cars that may still set out. <paramref name="coming"/>: the guests of the station who drive and are not at the hill yet. Those among
        /// them who have parked count twice, so a car too few is sent and never one too many.</summary>
        public static int Room(int spaces, int parked, int coming) => SkiDayRules.CarRoom(spaces, parked, coming);
    }

    /// <summary>The guests who chose the bus (CarGuest.Chooses). At the bus they come after the others, until the end of the next day: some go home after midnight.</summary>
    public sealed class ChoseBus<T>
    {
        private readonly Dictionary<T, int> m_Day = new Dictionary<T, int>();
        private readonly List<T> m_Old = new List<T>();

        public bool Any => m_Day.Count > 0;

        public bool Has(T guest) => m_Day.ContainsKey(guest);

        /// <summary>A new ski day: only its own group counts from here on.</summary>
        public void Goes(T guest, CarGuest who, int day)
        {
            if (who == CarGuest.Chooses)
                m_Day[guest] = day;
            else
                m_Day.Remove(guest);
        }

        /// <summary><paramref name="day"/> is over. Its guests stay, those of the days before go.</summary>
        public void EndDay(int day)
        {
            m_Old.Clear();
            foreach (KeyValuePair<T, int> guest in m_Day)
                if (guest.Value != day)
                    m_Old.Add(guest.Key);
            foreach (T guest in m_Old)
                m_Day.Remove(guest);
        }

        public void Clear() => m_Day.Clear();
    }
}
