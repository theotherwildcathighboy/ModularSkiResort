// Park and ride at a Ski Bus Station: who drives there, how many cars, and which homes are asked. The rest of his day is a bus guest's
// (SkiBusPlanRules), with the drive in place of the walk to the stop.
// CarAnswer: how far each person around a station got today, for the log.
// One person per car and household: the guests get off the evening bus one by one, and the game would send the family of the driver home on foot.
// Pure file: System only, Burst-safe (tests/ResortBatch SkiBusParkTests).
// Engine notes: EngineNotes/SkiCoachSystem.md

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
        NoCar = 3,       // no car of his own is parked, the household has no free one, or his bicycle is away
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

    public static class SkiBusParkRules
    {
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

        /// <summary>People up to this far (m) from a station drive there. Who lives within SkiBusPlanRules.WalkM of a stop walks.</summary>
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
