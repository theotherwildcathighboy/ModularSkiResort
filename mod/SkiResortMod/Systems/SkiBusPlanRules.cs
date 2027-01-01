// Who takes the Ski Bus in the morning: how far people walk to the stop, which run they can reach, whether the day is long enough, and how
// many of them want to go. The coach's hours come from SkiBusRideRules, the chance of a ski day from SkiDayRules.
// - Offer: the next run a stop can offer.
// - Judge: one person's morning against that run. BusAnswer: what came of it. Replaces: which answer of a day the log counts.
// Pure file: System only, Burst-safe (tests/ResortBatch links it).
// Engine notes: EngineNotes/SkiCoachSystem.md

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>What came of one person within the walk of a stop today. In the order of how far he got: the log counts each person once, at
    /// his answer of the day (SkiBusPlanRules.Replaces).</summary>
    public enum BusAnswer : byte
    {
        Away = 0,        // not at home, or not a person who goes out by himself (moving away, ill)
        NearLodge = 1,   // a lodge with a road is within a walk
        Asleep = 2,
        Duty = 3,        // work or school
        Busy = 4,        // another trip, a meeting, shopping
        NotToday = 5,    // the household does not want to ski today
        NoTimeUp = 6,    // reaches no run
        NoTimeHome = 7,  // would not be home by bedtime or work
        NoSeat = 8,
        NoRoom = 9,      // the ski area is full
        ChildAlone = 10, // a child without an adult of its household on the same run
        Early = 11,      // wants to go, the run is later
        Planned = 12,
        Count = 13,
    }

    /// <summary>The people who were planned for a stop after its free seats were counted. The count of the seats names the last list of guests that it
    /// knows (a revision). Without this, two looks in a row give the same seats away twice.</summary>
    public sealed class NewBusGuests<TStop>
    {
        private readonly List<KeyValuePair<TStop, int>> m_Guests = new List<KeyValuePair<TStop, int>>();

        public void Add(TStop stop, int revision) => m_Guests.Add(new KeyValuePair<TStop, int>(stop, revision));

        /// <summary>The seats are counted with every guest up to this revision.</summary>
        public void Counted(int revision) => m_Guests.RemoveAll(g => g.Value <= revision);

        public int At(TStop stop)
        {
            int people = 0;
            foreach (KeyValuePair<TStop, int> g in m_Guests)
                people += EqualityComparer<TStop>.Default.Equals(g.Key, stop) ? 1 : 0;
            return people;
        }

        public void Clear() => m_Guests.Clear();
    }

    public static class SkiBusPlanRules
    {
        /// <summary>People within this straight distance (m) walk to the stop. hubRules.ts RULE_DIST_M.busWalk is its mirror (test-hub-rules T-units.3):
        /// the build tile and the tooltip while placing name it.</summary>
        public const float WalkM = 500f;

        /// <summary>Meters a person walks in an hour on the clock, and the detour of streets against the straight line.</summary>
        public const double WalkMPerHour = SkiLiftWalkMps * SkiBusRideRules.DriveSecondsPerHour, Detour = 1.25;
        private const double SkiLiftWalkMps = 1.67;   // SkiLiftDayRules.WalkMps, the vanilla pedestrian speed

        /// <summary>People set out so that they are at the stop up to this long before the coach can leave.</summary>
        public const double MaxWait = 0.5;

        /// <summary>Nobody waits longer than this at the stop for a coach that cannot be there in time.</summary>
        public const double MostStopWait = 2.0;

        /// <summary>The pace of a coach on the road is read over at least this many hours: a red light is no jam.</summary>
        public const double PaceWindow = 0.5;

        /// <summary>The way home that a plan allows for until a ride taught it: twice the ride up. Never more than MostHome.</summary>
        public const double HomeFactor = 2.0, MostHome = 8.0;

        /// <summary>One evening makes the way home of a plan longer by at most so many hours. A jam on a single evening (9.6 to 12.8 h for the ride) must
        /// not empty the stop: with MostHome only 3 % of its guests are left, with half an hour more it is over 60 % (ResortBatch "bus way home").</summary>
        public const double MostWorse = 0.5;

        /// <summary>From here on the way home keeps most people away: only who goes to bed after about 23:00 has a day that is long enough.</summary>
        public const double FewComeFrom = 7.0;

        /// <summary>The way home as a plan allows for it, slower than SkiBusRideRules.Learn: all rides of an evening are one lesson. Without a ride it goes back toward the
        /// guess, because a stop without guests has no ride home that could teach a better one.</summary>
        public struct WayHome
        {
            public double Hours;   // after the last whole evening. 0: only the guess is known
            public double Sum;     // the rides since then
            public int Rides;

            public void Add(double hours)
            {
                Sum += hours;
                Rides++;
            }

            public double With(double guess)
            {
                double was = Hours > 0.0 ? Hours : guess;
                if (Rides == 0)
                    return was;
                double mean = Sum / Rides;
                return mean > was ? Math.Min(mean, was + MostWorse) : Hours > 0.0 ? was + (mean - was) * SkiBusRideRules.LearnWeight : mean;
            }

            public WayHome EndEvening(double guess) =>
                new WayHome { Hours = Rides > 0 ? With(guess) : Hours > guess ? Hours + (guess - Hours) * SkiBusRideRules.LearnWeight : Hours };
        }

        private static double GuessHome(in SkiBusRideRules.RideTimes times) => Math.Min(MostHome, times.UpMorning * HomeFactor);

        /// <summary>Once a day at HomeFrom, when each bus of the last evening is long back and no ride home of today has started.</summary>
        public static SkiBusRideRules.RideTimes EndEvening(SkiBusRideRules.RideTimes times)
        {
            times.HomePlan = times.HomePlan.EndEvening(GuessHome(times));
            times.NightPlan = times.NightPlan.EndEvening(GuessHome(times));
            return times;
        }

        /// <summary>The whole hours of the ride home when it is so long that few people come, else -1. The last rides count, not the shorter time of the plan. Before
        /// a ride home has taught it, nothing is said: the guess is no fact.
        /// <paramref name="share"/>: the part of that ride from the hill to this stop.</summary>
        public static int SlowHome(in SkiBusRideRules.RideTimes times, double share)
        {
            double plan = HomeOf(times, times.HomePlan) * share, rides = times.Home * share;
            return times.Known && (times.Learned & SkiBusRideRules.RideTimes.HomeBit) != 0 && plan >= FewComeFrom && rides >= FewComeFrom ? (int)Math.Round(rides) : -1;
        }

        /// <summary>A resident gets several leisure decisions a day, each with the chance of a ski day (SkiDayRules.Chance). A bus guest is asked once a
        /// day, so this many decisions count.</summary>
        public const int Decisions = 2;

        /// <summary>Nobody is asked before: the last people go to bed at 01:48, the first ones wake up at 04:12.</summary>
        public const double FromHour = 4.0;

        /// <summary>The homes are looked at in this many slices, one per pass. Odd, so no person always meets the pass at which the game handles
        /// that person (SkiPassDayRules.Turns).</summary>
        public const int Turns = 5;

        /// <summary>The next run of a stop, hours on the clock.</summary>
        public struct Offer
        {
            public bool Runs;
            public bool Sure;       // the coach is at the stop, or near enough to be there in time. Only then people set out
            public double Ready;    // the coach can leave the stop
            public double Latest;   // it leaves by then
            public double Goes;     // the plan of the day begins with this hour: the bus may wait so long with nobody on the way (SkiBusRideRules.IsLater), or it is the next one (Behind). 0: Ready
            public double Waits;    // hours after that in which it can still wait for a guest who is nearly there
            public double Up;       // the ride
            public double Home, Night;   // the way home a plan allows for, before and after SkiBusRideRules.NightFrom
            public bool NightRide;       // the last coach leaves the hill at night
            public double Walk;     // on foot between the hill end and the lodge, each way. 0: the bus stops at the lodge
            public double Spare;    // for who comes by car: he sets out so much sooner, because the streets may be full (SkiBusParkRules.Spare). It makes his day no shorter
            public int Seats;       // free, with everybody at the stop and on the way counted
            public int MoreSeats;   // free on a later run of another bus
        }

        /// <summary>Where the coach is, for the next run.</summary>
        public enum At : byte { None = 0, Down = 1, Stop = 2, Up = 3, Hill = 4 }

        /// <summary>The hours that a coach on the road still needs when the rest goes as well as the whole ride does as a rule.</summary>
        public static double RestHours(double restM, double roadM, double rideHours) =>
            restM >= 0.0 && roadM > 0.0 ? rideHours * Math.Min(restM / roadM, 2.0) : rideHours;

        /// <summary>The hours it needs at the pace it drives now. 0: not on the road long enough to tell. In a jam: very many.</summary>
        public static double PaceHours(double restM, double movedM, double movedHours) =>
            !(movedHours >= PaceWindow) || !(restM > 0.0) ? 0.0 : restM * movedHours / Math.Max(movedM, 0.1);

        /// <summary><paramref name="since"/>: the hour the coach left (Up) or arrived (Stop, Hill), below 0 when that was yesterday. On the way down
        /// <paramref name="rest"/> is RestHours and <paramref name="pace"/> PaceHours, infinite for a coach that cannot drive now.</summary>
        public static Offer OfferOf(in SkiBusRideRules.Day day, in SkiBusRideRules.RideTimes times, double hour, At at, double since, double rest, double pace, int seats)
        {
            var offer = new Offer { Seats = Math.Max(0, seats) };
            if (!day.Runs)
                return offer;
            switch (at)
            {
                case At.Stop:
                    offer.Ready = since + SkiBusRideRules.MinStand;
                    break;
                case At.Down:
                    offer.Ready = hour + rest + SkiBusRideRules.MinStand;
                    break;
                default:
                    double leave = at == At.None ? Math.Max(hour, day.Start)
                        : (at == At.Up ? Math.Max(hour, since + times.Up(since)) : hour) + SkiBusRideRules.MinStand;
                    offer.Ready = leave + times.Down(leave) + SkiBusRideRules.MinStand;
                    break;
            }
            offer.Ready = Math.Max(offer.Ready, day.FirstLeave);
            double sure = at == At.Down ? Math.Max(offer.Ready, hour + pace + SkiBusRideRules.MinStand) : offer.Ready;
            offer.Sure = (at == At.Down || at == At.Stop) && sure + times.Up(sure) <= day.LastArrive;
            offer.Ready = offer.Sure ? sure : offer.Ready;
            offer.Latest = SkiBusRideRules.LatestLeave(day, times, offer.Ready);
            offer.Goes = SkiBusRideRules.IsLater(day, times, offer.Ready) ? offer.Latest : 0.0;
            offer.Up = times.Up(offer.Latest);
            offer.Waits = SkiBusRideRules.MostWait(day, times, offer.Latest);
            offer.Runs = offer.Ready + times.Up(offer.Ready) <= day.LastArrive && hour <= offer.Latest;
            offer.NightRide = day.LastBus >= SkiBusRideRules.NightFrom;
            offer.Home = HomeOf(times, times.HomePlan);
            offer.Night = HomeOf(times, times.NightPlan);
            return offer;
        }

        /// <summary>The run of a bus that leaves by the hour on the board. Who would come later is told another run.</summary>
        public static Offer By(Offer offer, in SkiBusRideRules.Day day, in SkiBusRideRules.RideTimes times, double hour, double named)
        {
            offer.Ready = Math.Min(offer.Ready, named);
            offer.Latest = Math.Min(offer.Latest, named);
            offer.Goes = offer.Goes > 0.0 ? offer.Latest : 0.0;
            offer.Up = times.Up(offer.Latest);
            offer.Waits = SkiBusRideRules.MostWait(day, times, offer.Latest);
            offer.Runs = day.Runs && hour <= offer.Latest && offer.Ready + times.Up(offer.Ready) <= day.LastArrive;
            return offer;
        }

        /// <summary>The bus that loads is full with the people on their way, and the free seats are in one behind it: it stands there too, or is still on its way down. Its stand begins when
        /// the first one has left, at <paramref name="before"/> at the latest, and it may wait as long as a later run does. Only where runs wait for cars.</summary>
        public static Offer Behind(Offer offer, in SkiBusRideRules.Day day, in SkiBusRideRules.RideTimes times, double before)
        {
            offer.Goes = day.LaterHold > 0.0 ? Math.Max(offer.Goes, SkiBusRideRules.LatestLeave(day, times, before + SkiBusRideRules.MinStand)) : offer.Goes;
            return offer;
        }

        /// <summary><paramref name="way"/>: HomePlan or NightPlan of <paramref name="times"/>.</summary>
        public static double HomeOf(in SkiBusRideRules.RideTimes times, in WayHome way) => Math.Min(way.With(GuessHome(times)), MostHome);

        public static double WalkHours(double meters) => Math.Max(0.0, meters) * Detour / WalkMPerHour;

        /// <summary>The hours until somebody on foot is at the stop, <paramref name="ago"/> hours after he was seen so far from it. Who is farther away than the walk of a stop is on the way
        /// to his car: infinite, nobody can tell. <paramref name="onM"/>: SkiBusStationPlan.OnM.</summary>
        public static double ComesIn(double meters, double ago, double onM = 0.0) =>
            meters > WalkM ? double.PositiveInfinity : Math.Max(0.0, WalkHours(meters + onM) - ago);

        /// <summary>The hour at which a guest must stop skiing to be home by <paramref name="homeBy"/> (hours, over 24 after midnight). A ride at night
        /// is shorter, so a guest who can wait for it skis longer.</summary>
        public static double SkiUntil(in Offer offer, double walkHours, double homeBy)
        {
            double night = homeBy - walkHours - offer.Walk - offer.Night;
            return offer.NightRide && night >= SkiBusRideRules.NightFrom ? night : Math.Min(SkiBusRideRules.NightFrom, homeBy - walkHours - offer.Walk - offer.Home);
        }

        /// <summary>One person at home and free: can he take this run, ski long enough and be home in time? <paramref name="closes"/>: the lifts.
        /// <paramref name="onHours"/>: the last part of his walk, from the street on to the farthest bay of a station. For this part the bus waits when it can.</summary>
        public static BusAnswer Judge(in Offer offer, double hour, double walkHours, double homeBy, double closes, double onHours = 0.0)
        {
            if (!offer.Runs || hour + walkHours + offer.Spare - Math.Min(onHours, offer.Waits) > offer.Latest)
                return BusAnswer.NoTimeUp;
            double there = Arrives(offer, hour, walkHours), until = SkiUntil(offer, walkHours, homeBy);
            // No coach leaves the hill for home before HomeFrom.
            if (until < Math.Max(there + SkiDayRules.MinStayHours, SkiBusRideRules.HomeFrom))
                return BusAnswer.NoTimeHome;
            if (there + SkiDayRules.MinStayHours > closes)
                return BusAnswer.NoTimeUp;
            return offer.Seats <= 0 ? offer.MoreSeats > 0 ? BusAnswer.Early : BusAnswer.NoSeat : !offer.Sure || hour + walkHours + offer.Spare < offer.Ready - MaxWait ? BusAnswer.Early : BusAnswer.Planned;
        }

        /// <summary>Somebody who is not free now could still take this run: he is free from <paramref name="freeFrom"/> on.</summary>
        public static bool MayCome(in Offer offer, double freeFrom, double walkHours, double homeBy, double closes, double onHours = 0.0)
        {
            BusAnswer then = Judge(offer, freeFrom, walkHours, homeBy, closes, onHours);
            return then != BusAnswer.NoTimeUp && then != BusAnswer.NoTimeHome;
        }

        /// <summary>The same for a run that leaves when he is at the stop.</summary>
        public static bool MayComeAnyTime(Offer offer, double freeFrom, double walkHours, double homeBy, double closes)
        {
            offer.Ready = offer.Latest = Math.Max(offer.Ready, freeFrom + walkHours + offer.Spare);
            offer.Goes = 0.0;
            return Arrives(offer, freeFrom, walkHours) <= SkiBusRideRules.HomeFrom && MayCome(offer, freeFrom, walkHours, homeBy, closes);
        }

        /// <summary>The morning's look at the homes within the walk of a stop is for these people. The others plan their day as if there were no stop.
        /// <paramref name="nearLodge"/>: a lodge with a road is within a walk.</summary>
        public static bool AsksHome(in Offer offer, bool nearLodge) => offer.Runs && offer.Seats + offer.MoreSeats > 0 && !nearLodge;

        /// <summary>The log and the hub count each person once, at the last test that he reached. To want a later run is not an end: what came of it counts.</summary>
        public static bool Replaces(BusAnswer now, BusAnswer before) => now >= before || before == BusAnswer.Early;

        /// <summary>The bus cannot take this person today. A season pass holder may still drive.</summary>
        public static bool CannotRide(BusAnswer answer) => answer == BusAnswer.NoTimeUp || answer == BusAnswer.NoTimeHome || answer == BusAnswer.NoSeat;

        /// <summary>The hour at the lodge.</summary>
        public static double Arrives(in Offer offer, double hour, double walkHours) => Math.Max(Math.Max(offer.Ready, offer.Goes), hour + walkHours) + offer.Up + offer.Walk;

        /// <summary>What the long way leaves of the wish to go: 1 when the day has as much skiing as traveling, less when it has less, 0 under two hours
        /// of skiing.</summary>
        public static double TripWorth(double skiHours, double travelHours)
            => !(skiHours >= SkiDayRules.MinStayHours) ? 0.0 : Math.Min(1.0, 2.0 * skiHours / (skiHours + Math.Max(0.0, travelHours)));

        /// <summary>So many hours of skiing that the way takes nothing of the wish (TripWorth).</summary>
        public const double EnoughSki = 24.0;

        /// <summary>The answer of somebody whose household does not go today. Who has no time for the bus and would go with enough of it (<paramref name="withTime"/>) stays at home for the
        /// time, and not because nobody there wants to ski.</summary>
        public static BusAnswer StaysHome(BusAnswer answer, bool withTime) =>
            answer <= BusAnswer.NotToday || withTime && (answer == BusAnswer.NoTimeUp || answer == BusAnswer.NoTimeHome) ? answer : BusAnswer.NotToday;

        /// <summary>The household's chance of a ski day by bus today. <paramref name="decision"/>: the area's chance for one leisure decision without
        /// the distance. A season pass holder goes at least as often as the holders who live near (<paramref name="holderShare"/>).</summary>
        public static double DayChance(double decision, double holderShare, double tripWorth)
        {
            double no = 1.0;
            for (int i = 0; i < Decisions; i++)
                no *= 1.0 - SkiDayRules.Unit01(decision);
            return Math.Max(1.0 - no, SkiDayRules.Unit01(holderShare)) * SkiDayRules.Unit01(tripWorth);
        }

        /// <summary>One roll per household and game day, by a key that the game saves (its first member, SkiPassDayRules.PersonKey).</summary>
        public static double DayRoll(ulong household, int dayKey)
            => SkiDayRules.UnitOf(SkiDayRules.Mix64(SkiDayRules.Mix64(household ^ DaySalt) ^ (uint)dayKey));

        private const ulong DaySalt = 0x534B494255533031UL;   // "SKIBUS01"
    }
}
