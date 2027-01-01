// The Ski Bus's timetable: when a coach starts at the hill, how long it stands at each end, when it drives and when it goes.
// A coach has no saved state. Where it stands, where it drives to and the hour on the clock decide, so it goes on after every load.
// - RideTimes: the hours of a ride per stop, up, down and home, by the time of day. The road search gives the first guess, real rides
//   teach the rest. Memory only.
// - Day: today's hours of one stop. AtStop / AtHill: what a standing coach does now. Due: whether a missing coach is made now.
// - LeavesTraffic: when a coach in a jam steps out of the traffic. The accident, the missing road: how long the coach stands.
// Pure file: System only (tests/ResortBatch links it).
// Engine notes: EngineNotes/SkiCoachSystem.md

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public static class SkiBusRideRules
    {
        /// <summary>Real seconds of driving in one hour on the clock (SkiDayRules.FramesPerHour at 60 frames).</summary>
        public const double DriveSecondsPerHour = SkiDayRules.FramesPerHour / 60.0;

        /// <summary>No coach leaves the stop before 05:15: the people it is for are asleep.</summary>
        public const double EarliestLeave = 5.25;
        /// <summary>The first coach is at the hill this long before the lifts open.</summary>
        public const double BeforeOpening = 0.5;
        /// <summary>On a powder day the first of two or more buses is there this long before: people want the first tracks.</summary>
        public const double BeforePowder = 1.5;
        /// <summary>The first coach is at the stop this long before it leaves.</summary>
        public const double StandBefore = 0.5;
        /// <summary>A stop between two rides of a day.</summary>
        public const double MinStand = 0.25;
        /// <summary>The stand at the stop after the last ride home.</summary>
        public const double EveningStand = 0.5;
        /// <summary>From here on the coach stands ready at the hill: the way home is long, and the first guests want to be in bed in time. No ride
        /// down for more guests that is not back by now.</summary>
        public const double HomeFrom = 14.0;
        /// <summary>The coach waits for nobody at the hill longer than this after the lifts close.</summary>
        public const double AfterClosing = 1.0;
        /// <summary>The first guest who is ready for the way home waits this long for more, when the coach can be back for the others.</summary>
        public const double HomeHold = 1.0;
        /// <summary>When it cannot be back in time, there is one ride home for all. After this wait of the first guest the day ends for everybody who
        /// has had MinStayHours.</summary>
        public const double CallAfter = 3.0;
        /// <summary>With no bus at the hill, one comes after this wait of the first guest in any case, also while others still ski.</summary>
        public const double MostHomeHold = 6.0;
        /// <summary>The longest wait that the plans allow for a guest whom the coach cannot take on this ride home: until it is back (BackForLast), and until
        /// the last load of an evening goes (EveningSeats).</summary>
        public const double MostEveningWait = 4.0;
        /// <summary>A guest whose coach was late still gets off for this much skiing (on time it is SkiDayRules.MinStayHours).</summary>
        public const double LeastSki = 1.0;
        /// <summary>A guest who has waited this long at the hill for a coach goes home by the ways of the city (EndsWait). A coach that stands there leaves with
        /// him then (GoesHome).</summary>
        public const double MostHomeWait = 8.0;
        /// <summary>Nobody can fetch the others soon: that coach still takes the guests who are ready within this time. One who waits since the early morning would else take it away half empty.</summary>
        public const double LastHomeHold = 0.5;
        /// <summary>That coach waits for those who are on the way to it, so its guests stay for so much longer. The walk takes less than an hour.</summary>
        public const double LeavesWithin = 2.0;
        /// <summary>The coach starts its day at the hill no earlier than this.</summary>
        private const double EarliestStart = 0.25;

        /// <summary>The buses wait this long for a guest who is in a building next to the lodge.</summary>
        public const double InsideHold = 1.0;
        /// <summary>The last bus home waits this long for a guest after the last call. In the game the ride up, the run and the way to the lodge took up to
        /// 3.8 h on the clock.</summary>
        public const double CallHold = 5.0;
        private const double AtLodgeM = 500.0;

        /// <summary>A building this far from the lodge and from the stop, in meters, is a place at the hill: who comes out of it still goes home by coach.</summary>
        public static bool IsAtLodge(double toLodgeM, double toStopM) => toLodgeM <= AtLodgeM && toLodgeM < toStopM;

        /// <summary>A ride that starts before this hour is a morning ride: the roads are empty.</summary>
        public const double MorningEnds = 10.0;
        /// <summary>From here on the roads are empty again: a ride home at 23:00 says nothing about one at 16:00.</summary>
        public const double NightFrom = 20.0;
        /// <summary>The first guesses against a morning ride. Measured on 7 km: 1.2 to 1.7 h up at dawn, 2.8 to 3.5 h up from 10:00 to 15:00, 6.2 to
        /// 6.7 h home after 14:40, and on 5 km 1.7 h home at 23:00. So a ride later in the day and at night counts twice the morning's, and the way
        /// home in the afternoon twice that.</summary>
        public const double LaterFactor = 2.0, HomeFactor = 2.0;
        /// <summary>The weight of a new ride in a learned time. The first real ride replaces the guess.</summary>
        public const double LearnWeight = 0.5;
        /// <summary>One ride moves a learned time to at most this many times its value: a day with one long jam is no timetable.</summary>
        public const double MostLesson = 2.0;
        /// <summary>A learned ride stays inside these hours: one jam or one jump of the clock never moves the timetable out of the day.</summary>
        public const double MinRide = 0.05, MaxRide = 12.0;

        /// <summary>A coach in a ring of vehicles that wait for each other leaves the traffic after LoopHold (the game removes the other vehicles of
        /// a ring within seconds, so most rings end before), and any coach that has not driven StillM in StillHold.</summary>
        public const double LoopHold = 0.1, StillHold = 1.0;
        public const float StillM = 10f;

        /// <summary>After an accident a replacement takes the ride over on the spot when this much time has passed. The game itself lets a damaged
        /// vehicle stand for 1.3 hours and then removes it.</summary>
        public const double AccidentStand = 0.5;
        private const float LaneEndM = 5f;
        /// <summary>Where on its lane (0 to 1) a coach goes on after an accident: next to where it slid (<paramref name="wreck"/>), not behind the point where
        /// it was. Never at the lane's very end, where the lanes of a junction begin in every direction.</summary>
        public static float BackAt(float wreck, float was, float lengthM)
        {
            float last = lengthM > 2f * LaneEndM ? 1f - LaneEndM / lengthM : 0.5f;
            return System.Math.Min(System.Math.Max(wreck, was), last);
        }
        /// <summary>A coach that does not even find a road past the wrecks looks again after RoadAgain, and goes after RoadGiveUp.</summary>
        public const double RoadAgain = 0.25, RoadGiveUp = 3.0;
        /// <summary>A coach that is there but has lost the parts it drives with goes after this. Longer than any stand the game gives a wreck.</summary>
        public const double MostMissing = 1.5;

        /// <summary>The hours of a ride, by direction and part of the day: down before 10:00, down for another run, the way home from HomeFrom on,
        /// and at night. A later time never reads shorter than the morning's.</summary>
        public struct RideTimes
        {
            public double UpMorning, UpLater, DownMorning, DownLater, Home, Night;
            public byte Learned;   // a bit per number above that a real ride has taught
            public SkiBusPlanRules.WayHome HomePlan, NightPlan;   // Home and Night as the guests' plans have them

            public const byte HomeBit = 16, NightBit = 32;

            /// <summary>The bit of the number that a ride which leaves at this hour teaches.</summary>
            public static byte BitOf(bool up, double hour) =>
                up ? (byte)(hour < MorningEnds ? 1 : 2) : hour < MorningEnds ? (byte)4 : hour < HomeFrom ? (byte)8 : hour < NightFrom ? HomeBit : NightBit;

            /// <summary>A real ride has taught the hours of a ride that leaves then. False: they are the guess.</summary>
            public bool Taught(bool up, double hour) => (Learned & BitOf(up, hour)) != 0;
            public bool Known => UpMorning > 0.0;
            public double Up(double hour) => hour < MorningEnds ? UpMorning : Math.Max(UpMorning, UpLater);
            public double Down(double hour) => hour < MorningEnds ? DownMorning : Math.Max(DownMorning, hour < HomeFrom ? DownLater : hour < NightFrom ? Home : Night);
        }

        /// <summary>The first guess from the seconds the road search gives for one way.</summary>
        public static RideTimes FromRoad(double seconds)
        {
            double hours = Ride(seconds / DriveSecondsPerHour), later = Ride(hours * LaterFactor);
            return new RideTimes { UpMorning = hours, UpLater = later, DownMorning = hours, DownLater = later, Home = Ride(later * HomeFactor), Night = later };
        }

        /// <summary>The times after one real ride of <paramref name="hours"/> that left at <paramref name="leftHour"/>. A ride up before EarliestLeave is
        /// the empty coach after the last ride home: it takes no guests, and the late evening's traffic is no lesson for the morning.</summary>
        public static RideTimes Learn(RideTimes times, bool up, double leftHour, double hours)
        {
            if (!times.Known || !(hours > 0.0) || double.IsInfinity(hours) || up && leftHour < EarliestLeave)
                return times;
            byte bit = RideTimes.BitOf(up, leftHour);
            double weight = (times.Learned & bit) != 0 ? LearnWeight : 1.0;
            times.Learned |= bit;
            double Next(double was) => Ride(was + (Math.Min(hours, was * MostLesson) - was) * weight);
            switch (bit)
            {
                case 1: times.UpMorning = Next(times.UpMorning); break;
                case 2: times.UpLater = Next(times.UpLater); break;
                case 4: times.DownMorning = Next(times.DownMorning); break;
                case 8: times.DownLater = Next(times.DownLater); break;
                case RideTimes.HomeBit: times.Home = Next(times.Home); times.HomePlan.Add(Ride(hours)); break;
                default: times.Night = Next(times.Night); times.NightPlan.Add(Ride(hours)); break;
            }
            return times;
        }

        /// <summary>A stop without rides learns nothing, so times too long for a day go halfway back to the road search's guess
        /// <paramref name="first"/>: one bad day never ends its service.</summary>
        public static RideTimes Relax(RideTimes times, in RideTimes first)
        {
            if (!times.Known || !first.Known)
                return times;
            double Next(double was, double guess) => was + (guess - was) * LearnWeight;
            times.UpMorning = Next(times.UpMorning, first.UpMorning);
            times.UpLater = Next(times.UpLater, first.UpLater);
            times.DownMorning = Next(times.DownMorning, first.DownMorning);
            times.DownLater = Next(times.DownLater, first.DownLater);
            times.Home = Next(times.Home, first.Home);
            times.Night = Next(times.Night, first.Night);
            return times;
        }

        /// <summary>A ride that lasts this much longer than its learned time, and at least this many hours more, is a jam that the player hears about. Until a ride has taught that
        /// time it is the road search's guess, on a free road, and a normal ride can take twice as long.</summary>
        private const double StuckFactor = 1.5, StuckHours = 1.0, GuessFactor = 2.5, GuessHours = 2.0;

        public static bool IsStuck(double rode, double expected, bool taught) =>
            rode >= (taught ? Math.Max(expected * StuckFactor, expected + StuckHours) : Math.Max(expected * GuessFactor, expected + GuessHours));

        /// <summary>A jam has cost the first run of today: by day it has not left, none is offered any more, and a bus is <paramref name="stuck"/>. Once
        /// <paramref name="lost"/>, it stays so until a run is offered again or the day ends (the bus comes too late).</summary>
        public static bool LosesDay(in Day day, double hour, bool ranUp, bool offered, bool stuck, bool lost) =>
            day.Runs && !ranUp && !offered && (lost || stuck && !IsNight(day, hour));

        private static double Ride(double hours) => hours > MinRide ? Math.Min(hours, MaxRide) : MinRide;   // NaN reads MinRide

        /// <summary>Today's hours of one stop. Runs false: no coach is made today, and one that drives goes home to the hill.</summary>
        public struct Day
        {
            public bool Runs;
            public bool Open;          // the area is open. With Runs false the rides are too long for a day
            public double Start;       // the coach leaves the hill for the first ride
            public double FirstLeave;  // the first coach leaves the stop
            public double EarlyLeave;  // on a powder day the first of two or more (SkiBusFleetRules.IsEarly). Else FirstLeave
            public double LastArrive;  // a ride up is worth it when it arrives by now: MinStayHours of skiing are left, and the coach is there for the way home
            public double LastBus;     // the latest hour for the last coach from the hill: with everybody up aboard it leaves before
            public bool NightAtStop;   // SkiBusRideRules.NightAtStop
            public double Hold;        // MaxHold, or less on a route with more stops (SkiBusRouteRules.HomeHold)
            public double LaterHold;   // ParkHold at a station to which people come by car today: for a run after the first hour of the morning (IsLater). 0: as Hold
            public double FirstBy;     // after a load before that hour: a run that is ready by now is still the first one (FirstAfterLoad). 0: no load
        }

        /// <summary>Where a coach spends the night after the last ride home. True: it stands at the stop until the first run up, with no empty ride down
        /// in the morning. False: it drives back to the hill and is removed there.</summary>
        public const bool NightAtStop = true;

        /// <summary><paramref name="opens"/> / <paramref name="closes"/>: the lifts' hours today, closes 0 = closed all day.
        /// <paramref name="hasCoach"/>: the stop has a coach, so it needs no new one from the hill in the morning. <paramref name="powder"/>: a powder day at a stop where two of
        /// its buses can stand (SkiBusFleetRules.HasEarlyRun). The early run needs a time for one more run of its bus, else it would only take that bus from the
        /// people who get up later. After it (<paramref name="ranUp"/>) the others wait twice as long, or they leave half full.</summary>
        public static Day DayOf(bool areaOpen, double opens, double closes, in RideTimes times, bool hasCoach = false, bool nightAtStop = NightAtStop, bool powder = false, bool ranUp = false)
        {
            var day = new Day
            {
                FirstLeave = Math.Max(EarliestLeave, opens - BeforeOpening - times.UpMorning),
                LastArrive = Math.Min(closes - SkiDayRules.MinStayHours, HomeFrom),
                LastBus = closes + AfterClosing,
                NightAtStop = nightAtStop,
                Hold = MaxHold,
            };
            day.EarlyLeave = day.FirstLeave;
            day.Start = StartFor(day, times);
            day.Runs = day.Open = areaOpen && times.Known && closes > 0.0;
            // a coach that spent the night at the stop needs no ride down
            day.Runs = Worth(day, times, day.Start) || day.Runs && hasCoach && nightAtStop && day.FirstLeave + times.UpMorning <= day.LastArrive;
            if (!powder || !Worth(day, times, day.FirstLeave + times.UpMorning + MinStand))
                return day;
            day.EarlyLeave = Math.Max(EarliestLeave, opens - BeforePowder - times.UpMorning);
            day.Start = StartFor(day, times);
            if (ranUp && day.EarlyLeave < day.FirstLeave)
                day.Hold = 2.0 * MaxHold;
            return day;
        }

        private static double StartFor(in Day day, in RideTimes times) => Math.Max(EarliestStart, day.EarlyLeave - StandBefore - times.DownMorning);

        /// <summary>The day as the early bus of a powder day has it: it waits for people no longer than until the others can leave.</summary>
        public static Day Early(Day day)
        {
            day.Hold = Math.Min(day.Hold, day.FirstLeave - day.EarlyLeave);
            day.FirstLeave = day.EarlyLeave;
            day.LaterHold = 0.0;
            return day;
        }

        /// <summary>What a standing coach does now. Go = drive to the other end. Remove only at the hill.</summary>
        public enum Order : byte { Hold = 0, Go = 1, Remove = 2 }

        /// <summary>The night: after the last coach's hour, or before the first one starts.</summary>
        private static bool IsNight(in Day day, double hour) => hour >= day.LastBus || hour < day.Start;

        /// <summary>The people of a stop, as the coach needs them.</summary>
        public struct People
        {
            public int Waiting;   // at the stop, not aboard yet
            public int Coming;    // on the way to the stop
            public int Asking;    // at home, they want a later run
            public int Aboard, Seats;
            public int Fetch;     // at the hill, waiting for a coach home
            public int Up;        // at the hill, waiting or skiing
            public int OnWay;     // at the other stops of the route, waiting or coming, and no bus on the road has a seat for them (SkiBusRouteRules)
            public int Far;       // at the other stops of the route, they want a later run and set out only when a bus has left here
            public IReadOnlyList<double> Comes;   // for each of Coming the hours until he is at the stop, infinite while nobody can tell. Null: only the number is known
            public double Part;   // on a route: the part of the ride up that lies between this stop and the hill
            public double Named;  // the hour on the clock at which the bus that loads here leaves, as the board has named it (SkiBusBoard.Kept). 0: none

            /// <summary>Those of Coming who are at the stop within so many hours. All of them when only the number is known.</summary>
            public int ComesWithin(double hours)
            {
                if (Comes == null)
                    return Coming;
                int n = 0;
                for (int i = 0; i < Comes.Count; i++)
                    n += Comes[i] <= hours ? 1 : 0;
                return Math.Min(n, Coming);
            }

            /// <summary>Somebody is at the stop, or can be there within so many hours. Who sits in his car or is not out of the door yet can.</summary>
            public bool MayCome(double hours)
            {
                bool may = Waiting > 0;
                for (int i = 0; Coming > 0 && Comes != null && i < Comes.Count && !may; i++)
                    may = Comes[i] <= hours || double.IsInfinity(Comes[i]);
                return may;
            }

            /// <summary>The bus keeps the named hour: somebody is there for it, or will be. For nobody it does not leave.</summary>
            public bool Keeps(double hour) => Named > 0.0 && (Aboard + Waiting > 0 || Comes != null && ComesWithin(Named + LastStand - hour) > 0);
            public bool Full => Seats > 0 && Aboard + OnWay >= Seats;
            public bool Any => Waiting + Coming + Asking + OnWay > 0;
        }

        /// <summary>The guests of a stop who are at the hill and go home with the coach.</summary>
        public struct Home
        {
            public int Ready;       // their day is over: they wait at the lodge or sit in the coach there
            public int Waiting;     // of these, not aboard yet
            public int Stay;        // of these, at the lodge when nobody more sets out for the bus at the drop-off. They need seats in the other buses
            public int Skiing;      // their day goes on
            public int Seats;
            public double Longest;  // the hours the first one has been ready
            public bool Covered;    // other buses of the stop take those who are not ready yet (SkiBusFleetRules)
            public double Held;     // the hours until the one that the board at the drop-off has named for this bus (SkiBusBoard.Kept), 0 = it has come, or there is no board
            public bool Due;        // that hour has come
            public IReadOnlyList<double> Ends;   // for each of Skiing the hours until his day ends as planned, 0 = overdue. For the board
            public double FirstIn, LastIn;   // of these the first one that is still to come (0 = none), and the last one
            public double CoverIn;  // the hours until so many of them have ended their day that other buses take the rest. Infinite: no other one
            public bool Any => Ready + Skiing > 0;
        }

        /// <summary>The longest a coach waits at the stop for people on the way: a walk of 500 m takes about 2 hours on the clock, and people wake up
        /// between 04:12 and 09:00. Twice as long after the early run of a powder day (DayOf).</summary>
        public const double MaxHold = 1.5;

        /// <summary>The same for a run after the first hour of the morning at a station with parking spaces. Who comes by car sets out up to 2.6 hours before (SkiBusParkRules.DriveHours with
        /// MostSlow, 3 km), and is told the next run only. Much longer would cost those aboard more of their ski day than it brings.</summary>
        public const double ParkHold = 2.5;

        /// <summary>A guest who needs no longer than this is nearly there: 60 m to a station and 20 m on to its farthest bay.</summary>
        public const double LastStand = 1.0 / 3.0;

        /// <summary>The last coach waits for such guests, up to this long after its latest hour.</summary>
        public const double LastWait = 0.5;

        /// <summary>The hours that the last coach can wait after its latest hour (LastWait) without coming too late to the hill.</summary>
        public static double MostWait(in Day day, in RideTimes times, double latest) => Math.Max(0.0, Math.Min(LastWait, day.LastArrive - times.Up(latest) - latest));

        /// <summary>The latest hour at which a coach that was ready at <paramref name="ready"/> leaves with people.</summary>
        public static double LatestLeave(in Day day, in RideTimes times, double ready) =>
            IsLater(day, times, ready) ? Math.Max(LatestLeave(day, times, ready, day.Hold), LatestLeave(day, times, ready, day.LaterHold)) : LatestLeave(day, times, ready, day.Hold);

        private static double LatestLeave(in Day day, in RideTimes times, double ready, double hold) => Math.Max(ready, Math.Min(ready + hold, day.LastArrive - times.Up(ready + hold)));

        /// <summary>A run that is ready only after the latest hour of the first one, at a station with parking spaces. It waits for people who come by car: LaterHold, also while nobody is on
        /// the way just then. The first run keeps its hour for the people who walk.</summary>
        internal static bool IsLater(in Day day, in RideTimes times, double ready) => day.LaterHold > day.Hold && ready > Math.Max(day.FirstBy, LatestLeave(day, times, day.FirstLeave, day.Hold));

        /// <summary>After a load the stand of a bus counts from that hour on, and its first guests may have waited much longer. Day.FirstBy when the first run's hour was still to come
        /// at the load (<paramref name="loaded"/>), else 0.</summary>
        public static double FirstAfterLoad(in Day day, in RideTimes times, double loaded) => loaded < LatestLeave(day, times, day.FirstLeave, day.Hold) ? loaded + MinStand + SeenWithin : 0.0;

        /// <summary>The buses of a save are seen within this time after the load.</summary>
        private const double SeenWithin = 0.1;

        /// <summary>A coach parked at the stop by day: nobody wants a ride and nobody is at the hill. Its stand begins with the next guest. So the first run of
        /// a day never leaves empty while people still wake up: for guests who are still skiing at the hill it leaves at the first run's latest hour.</summary>
        public static bool Parks(in Day day, in RideTimes times, double hour, bool ranUp, in People people) =>
            day.NightAtStop && day.Runs && !IsNight(day, hour) && people.Waiting + people.Coming + people.OnWay + people.Far + people.Aboard == 0 &&
            (people.Up == 0 || !ranUp && people.Fetch == 0 && hour < LatestLeave(day, times, day.FirstLeave));

        /// <summary>A coach at the stop. <paramref name="stood"/>: the hours it has stood there. Guests who wait at the hill for the way home come first.
        /// After the hour of the last bus that also holds with somebody on the way to a stop: no ride up is left for him. Before the first run it waits for such
        /// people and takes them along. By day it leaves when it is full, when nobody waits or is on the way, or at the latest hour. The first run of a day
        /// (<paramref name="ranUp"/> false) with free seats waits for the latest hour: most people still sleep. So does a later one at a station with parking spaces (IsLater). In the night it stays and takes the first ride. Without NightAtStop it goes home to
        /// the hill, unless it would not be there before the next day starts. When only the people further on make it full, it still waits until the latest hour
        /// for its own guests who can be here by then: the board has named them that hour. The named hour is never passed for people who come later.</summary>
        public static Order AtStop(in Day day, in RideTimes times, double hour, double stood, in People people, bool ranUp = true)
        {
            if (!day.Runs || people.Fetch > 0 && (hour >= day.LastBus || people.Waiting + people.Coming + people.OnWay == 0))
                return stood >= MinStand ? Order.Go : Order.Hold;
            if (IsNight(day, hour))
            {
                double left = day.Start - hour + (hour >= day.LastBus ? 24.0 : 0.0);
                return !day.NightAtStop && stood >= EveningStand && times.Up(hour) <= left ? Order.Go : Order.Hold;
            }
            StandOf(day, times, hour, stood, people, out double ready, out double latest);
            if (hour < ready)
                return Order.Hold;
            if (people.Waiting + people.Coming == 0 && (ranUp && !IsLater(day, times, hour - stood + MinStand) || people.Aboard == 0) || people.Seats > 0 && people.Aboard >= people.Seats)
                return Order.Go;
            if (hour >= latest)
                return WaitsForLast(day, times, hour, stood, people) ? Order.Hold : Order.Go;
            return people.Full && (people.Comes == null || !people.MayCome(latest - hour + Math.Min(LastStand, MostWait(day, times, latest)))) ? Order.Go : Order.Hold;
        }

        /// <summary>The hours from which on, and by which, a coach that has stood here so long leaves. The hour on the board counts for both.</summary>
        private static void StandOf(in Day day, in RideTimes times, double hour, double stood, in People people, out double ready, out double latest)
        {
            ready = Math.Max(day.FirstLeave, hour - stood + MinStand);
            latest = LatestLeave(day, times, ready);
            if (!people.Keeps(hour))
                return;
            ready = Math.Min(ready, people.Named);
            latest = Math.Min(latest, people.Named);
        }

        /// <summary>The latest hour is over, but a guest gets on now or is nearly there. Not when the coach would come too late to the hill.</summary>
        public static bool WaitsForLast(in Day day, in RideTimes times, double hour, double stood, in People people)
        {
            if (people.Comes == null || !day.Runs || IsNight(day, hour) || people.Aboard >= people.Seats)
                return false;
            StandOf(day, times, hour, stood, people, out _, out double latest);
            double last = latest + MostWait(day, times, latest);
            return hour >= latest && hour < last && people.Waiting + people.ComesWithin(Math.Min(LastStand, last - hour)) > 0;
        }

        /// <summary>The coach at the hill leaves for home now: every guest who is up is ready, or it is full. With somebody to fetch the others later it also
        /// goes when the first guest has waited HomeHold, and when the lifts have been closed for a while. Else it is the last ride, and it waits for
        /// all of them: CallsAll ends their day, and who does not come within CallHold no longer counts as Skiing. After MostHomeWait of the first guest
        /// (and LastHomeHold, when nobody fetches the others soon) it leaves in any case, and the others take the next one. Never without a guest. Before the hour on the board only when it is full or everybody is
        /// ready. At that hour it needs no other wait, as long as somebody can fetch the others.</summary>
        public static bool GoesHome(in Day day, in RideTimes times, double hour, in Home home)
        {
            if (home.Ready == 0)
                return false;
            if (home.Skiing == 0 || home.Seats > 0 && home.Ready >= home.Seats || home.Longest >= MostHomeWait + (home.Covered || BackForLast(day, times, hour) ? 0.0 : LastHomeHold))
                return true;
            return home.Held <= 0.0 && (home.Covered && (!day.Open || IsNight(day, hour)) || (home.Due || home.Longest >= HomeHold) && (home.Covered || BackForLast(day, times, hour)));
        }

        /// <summary>A guest who waits at the hill goes home by the ways of the city now. <paramref name="hasBus"/>: he sits in a coach there or walks to it. While
        /// that coach can drive (<paramref name="drives"/>) his wait goes on, because it is about to leave with him. One that has not left within LeavesWithin
        /// keeps nobody.</summary>
        public static bool EndsWait(double waited, bool hasBus, bool drives) => waited >= MostHomeWait + (hasBus && drives ? LeavesWithin : 0.0);

        /// <summary>A day ends within this time after its planned end: the last run, and the way to the lodge.</summary>
        public const double EndsWithin = 1.0;

        /// <summary>The hour at which this bus leaves when the guests end their day as planned: the first one at which GoesHome holds. The first guest is then ready or
        /// expected, and on the last ride home everybody is. After a last call they have CallHold. Never more than MostHomeWait after the first guest,
        /// and LastHomeHold where GoesHome has it.
        /// <paramref name="least"/>: the hours that it still has to stand. In full StepMin. -1: nobody is ready, and no plan says when the first one will be.</summary>
        public static double HomeBy(in Day day, in RideTimes times, double hour, double least, in Home home)
        {
            if (home.Ready == 0 && (home.Skiing == 0 || home.FirstIn <= 0.0))
                return -1.0;
            double first = home.Ready > 0 ? hour - home.Longest : hour + home.FirstIn, last = hour + home.LastIn + EndsWithin, covers = home.Covered ? hour : hour + home.CoverIn + EndsWithin;
            double called = double.PositiveInfinity, at = Math.Max(hour, first), end = Math.Max(at, first + MostHomeWait + LastHomeHold);
            while (true)
            {
                double leaves = SkiBusBoard.NoSooner(Math.Max(at, hour + least)), by = Math.Max(at, leaves) + JustAfter;
                Home then = home;
                then.Held = 0.0;
                then.Due = false;
                then.Ready = Math.Max(1, home.Ready);
                then.Longest = by - first;
                then.Covered = by >= covers;
                then.Skiing = by >= Math.Min(last, called + CallHold) ? 0 : home.Skiing;
                if (at >= end || GoesHome(day, times, by, then))
                    return leaves;
                if (double.IsInfinity(called) && CallsAll(day, times, by, then))
                    called = at;
                // the rules change their answer only at these hours
                double next = end;
                for (int i = 0; i < 9; i++)
                {
                    double change = i == 8 ? first + MostHomeWait : i == 0 ? first + HomeHold : i == 1 ? first + CallAfter : i == 2 ? last : i == 3 ? covers : i == 4 ? HomeFrom : i == 5 ? NightFrom : i == 6 ? day.LastBus : called + CallHold;
                    next = change > at ? Math.Min(next, change) : next;
                }
                at = next;
            }
        }

        private const double JustAfter = 1e-6;

        /// <summary>The sooner of two hours of which 0 means none.</summary>
        public static double Sooner(double a, double b) => a <= 0.0 ? b : b <= 0.0 ? a : Math.Min(a, b);

        /// <summary>By day: a ride home that starts now is back at the hill before the last coach's hour, and soon enough for a guest who is ready right after it left.</summary>
        private static bool BackForLast(in Day day, in RideTimes times, double hour)
        {
            double up = hour + times.Down(hour) + MinStand, back = up + times.Up(up) + MinStand;
            return day.Open && !IsNight(day, hour) && back <= day.LastBus && back - hour <= MostEveningWait;
        }

        /// <summary>The coach would leave the last guests behind for a whole round trip: their day ends now, and all go home together. At night and in a closed
        /// area at once. The hour on the board allows for this call.</summary>
        public static bool CallsAll(in Day day, in RideTimes times, double hour, in Home home) =>
            !home.Covered && home.Ready > 0 && home.Skiing > 0 && (home.Longest >= CallAfter || !day.Open || IsNight(day, hour)) && !BackForLast(day, times, hour);

        /// <summary>The guests that one coach takes home in an evening. Everybody can be ready at once, so the second load waits for a round trip, the
        /// third for two. The way back up counts like the way home. One load until a real ride home taught its time.</summary>
        public static int EveningSeats(in RideTimes times, int seats)
        {
            if ((times.Learned & (RideTimes.HomeBit | RideTimes.NightBit)) == 0)
                return seats;
            double round = 2.0 * (Math.Max(times.Home, times.Night) + MinStand);
            return seats * (1 + (int)(MostEveningWait / round));
        }

        /// <summary>A coach at the hill. <paramref name="canStand"/>: false at a road end, where it would stand in the lane.
        /// <paramref name="asked"/>: somebody wants a run up. It has driven today's first run, so it goes down again only then, or with guests who go
        /// home. While a guest is up it stays. With nobody up its day ends with the last coach's hour.</summary>
        public static Order AtHill(in Day day, in RideTimes times, double hour, double stood, bool canStand, bool asked, in Home home)
        {
            bool getOn = canStand && home.Waiting > 0 && home.Ready - home.Waiting < home.Seats;   // they are aboard with the next step. Else the last guest stays behind
            Order go = !getOn && stood >= MinStand || !canStand && home.Waiting == 0 ? Order.Go : Order.Hold;
            if (GoesHome(day, times, hour, home) || asked && Worth(day, times, hour) || !canStand && home.Ready > home.Waiting)
                return go;
            if (!home.Any)
            {
                if (!day.Runs)
                    return Order.Remove;
                if (IsNight(day, hour))
                    return day.NightAtStop ? go : Order.Remove;
            }
            return canStand ? Order.Hold : Order.Remove;
        }

        /// <summary>A guest who gets off at this hour still skis. Else he stays in his seat for the ride back.</summary>
        public static bool SkisStill(double hour, double closes) => hour >= EarliestLeave && hour + LeastSki <= closes;

        /// <summary>A coach that leaves the hill now brings people up while there is still skiing left.</summary>
        public static bool Worth(in Day day, in RideTimes times, double hour)
        {
            double leave = Math.Max(hour + times.Down(hour) + MinStand, day.FirstLeave);
            return day.Runs && leave + times.Up(leave) <= day.LastArrive;
        }

        /// <summary>The runs to the hill that one bus can make on this day when nobody keeps it waiting: from FirstLeave on, each there by LastArrive.</summary>
        public static int RunsUp(in Day day, in RideTimes times)
        {
            int runs = 0;
            double leave = day.FirstLeave, there = leave + times.Up(leave);
            while (day.Runs && there <= day.LastArrive)
            {
                runs++;
                leave = there + MinStand;
                leave += times.Down(leave) + MinStand;
                there = leave + times.Up(leave);
            }
            return runs;
        }

        /// <summary>A stop without a coach gets one now, at the hill: for guests who go home, at any hour, or for a ride that is worth it. The first run of a
        /// day drives always (<paramref name="ranUp"/> false), a later one when somebody asks.</summary>
        public static bool Due(in Day day, in RideTimes times, double hour, bool ranUp, bool asked, in Home home) =>
            GoesHome(day, times, hour, home) || home.Ready > 0 && home.Longest >= MostHomeHold || day.Runs && !IsNight(day, hour) && (asked || !ranUp) && Worth(day, times, hour);

        /// <summary>A coach in a jam becomes a vehicle that waits for room beside the road: it blocks nobody and drives on when there is room.
        /// <paramref name="ringHours"/>: how long it has been part of a ring, 0 = it is in none. <paramref name="stillHours"/>: how long it stands.</summary>
        public static bool LeavesTraffic(double ringHours, double stillHours) => ringHours >= LoopHold || stillHours >= StillHold;

        /// <summary>07:30 as text, for the log.</summary>
        public static string Clock(double hour)
        {
            if (double.IsNaN(hour) || double.IsInfinity(hour))
                return "--:--";
            int minutes = (int)Math.Round(hour * 60.0) % 1440;
            minutes = minutes < 0 ? minutes + 1440 : minutes;
            return $"{minutes / 60:00}:{minutes % 60:00}";
        }
    }
}
