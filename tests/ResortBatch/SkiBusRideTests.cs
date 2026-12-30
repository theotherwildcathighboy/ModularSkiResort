// Tests for the Ski Bus's timetable (SkiBusRideRules): the learned rides, today's hours, what a standing coach does, and whole weeks of one
// stop played minute by minute with rides that take other times than expected, loads at any moment and coaches that get lost.
// Oracles are literal hand values or the plain rules of the plan, floats +-0.01.

using System;
using SkiResortMod.Systems;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using Order = SkiResortMod.Systems.SkiBusRideRules.Order;
using static ResortBatch.Tolerance;

namespace ResortBatch
{
    public static class SkiBusRideTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Times();
            Hours();
            Stands();
            Jams();
            Weeks();
        }

        private static Rides.RideTimes Known(double up, double down, double later = 2.0) =>
            new Rides.RideTimes { UpMorning = up, UpLater = up * later, DownMorning = down, DownLater = down * later, Home = down * later * 2.0 };

        private static void Times()
        {
            const string w = "bus ride times";
            s_Check(Near(Rides.DriveSecondsPerHour, 182.04, 0.01), w, "an hour on the clock is 182 s of driving");
            Rides.RideTimes t = Rides.FromRoad(273.0);
            s_Check(t.Known && Near(t.UpMorning, 1.5, 0.01) && Near(t.Up(12.0), 3.0, 0.01) && Near(t.Down(9.99), 1.5, 0.01) && Near(t.Down(10.0), 3.0, 0.01) && Near(t.Down(14.0), 6.0, 0.01), w,
                    "273 s of road: 1.5 h in the morning, 3 h later in the day, 6 h home");
            s_Check(!default(Rides.RideTimes).Known && Rides.FromRoad(double.NaN).UpMorning == Rides.MinRide && Rides.FromRoad(-1.0).UpMorning == Rides.MinRide &&
                    Rides.FromRoad(1e9).Home == Rides.MaxRide, w, "no road search yet: not known. A senseless answer stays in 0.05 to 12 h");
            Rides.RideTimes l = Rides.Learn(t, true, 6.0, 2.5);
            s_Check(Near(l.UpMorning, 2.0, 0.01) && l.UpLater == t.UpLater && l.DownMorning == t.DownMorning && l.DownLater == t.DownLater && l.Home == t.Home, w,
                    "a real ride up at 06:00 moves only that number, halfway");
            l = Rides.Learn(t, false, 17.5, 7.0);
            s_Check(Near(l.Home, 6.5, 0.01) && l.DownMorning == t.DownMorning && l.DownLater == t.DownLater && l.UpLater == t.UpLater, w, "a real ride home at 17:30 too");
            l = Rides.Learn(Rides.Learn(Rides.Learn(t, true, 6.0, double.NaN), true, 6.0, double.PositiveInfinity), true, 6.0, -2.0);
            s_Check(l.UpMorning == t.UpMorning && !Rides.Learn(default, true, 6.0, 2.0).Known, w, "no number, no lesson; nothing to learn from before the first guess");
            l = Rides.Learn(t, true, 0.5, 6.0);
            s_Check(l.UpMorning == t.UpMorning && l.UpLater == t.UpLater, w, "the empty ride up after midnight teaches nothing");
            l = t;
            for (int i = 0; i < 20; i++)
                l = Rides.Learn(l, true, 6.0, 4.5);
            s_Check(Near(l.UpMorning, 4.5, 0.01) && l.Up(15.0) >= l.Up(6.0), w, "twenty equal rides: that ride, and the afternoon never reads shorter");
            l = Rides.AtLeast(t, false, 5.0, 4.0);
            s_Check(Near(l.DownMorning, 4.0, 0.01) && l.UpMorning == t.UpMorning && Rides.AtLeast(t, false, 5.0, 1.0).DownMorning == t.DownMorning, w,
                    "gone after 4 h on the way: the ride takes at least 4 h; gone after 1 h teaches nothing");
            Rides.RideTimes far = Rides.AtLeast(t, false, 1.0, 12.0), next = Rides.Relax(far, t);
            s_Check(Near(far.DownMorning, 12.0, 0.01) && !Rides.DayOf(true, 9.0, 16.5, far).Runs && Near(next.DownMorning, 6.75, 0.01) && Rides.DayOf(true, 9.0, 16.5, next).Runs, w,
                    "a ride of 12 h ends the service for a day, not for good");
        }

        private static void Hours()
        {
            const string w = "bus hours";
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, Known(1.5, 1.5));
            s_Check(d.Runs && Near(d.FirstLeave, 7.0, 0.01) && Near(d.Start, 5.0, 0.01) && Near(d.LastArrive, 14.0, 0.01) && Near(d.LastBus, 17.5, 0.01), w,
                    "7 km: from the hill 05:00, from the stop 07:00, at the hill 08:30, ready for the way home by 14:00, last coach 17:30");
            s_Check(Near(Rides.DayOf(true, 9.0, 15.0, Known(1.5, 1.5)).LastArrive, 13.0, 0.01) && Near(Rides.DayOf(true, 9.0, 22.0, Known(1.5, 1.5)).LastArrive, 14.0, 0.01), w,
                    "a short winter day ends the runs up at 13:00, a night session does not move them");
            d = Rides.DayOf(true, 9.0, 16.5, Known(4.0, 4.0, 1.0));
            s_Check(d.Runs && d.FirstLeave == Rides.EarliestLeave && Near(d.Start, 0.75, 0.01), w, "a 4 h ride: not before 05:15, from the hill at 00:45");
            s_Check(!Rides.DayOf(true, 9.0, 16.5, Known(9.0, 1.0, 1.0)).Runs, w, "a ride of 9 h reaches the hill at 14:15: too late, no coach");
            s_Check(!Rides.DayOf(false, 9.0, 16.5, Known(1.5, 1.5)).Runs && !Rides.DayOf(true, 9.0, 0.0, Known(1.5, 1.5)).Runs && !Rides.DayOf(true, 9.0, 16.5, default).Runs, w,
                    "no open trail, lifts closed all day, ride time not known: no coach");
            s_Check(!Rides.DayOf(true, 10.5, 11.5, Known(0.2, 0.2)).Runs && Rides.DayOf(true, 10.0, 14.0, Known(0.2, 0.2)).Runs, w, "a polar hour of daylight: no coach. Four hours: one");
            s_Check(Rides.Clock(7.0) == "07:00" && Rides.Clock(17.999) == "18:00" && Rides.Clock(24.25) == "00:15" && Rides.Clock(double.NaN) == "--:--", w, "the clock as text");
        }

        private static void Stands()
        {
            const string w = "bus stands";
            Rides.RideTimes t = Known(1.5, 1.5), near = Known(0.3, 0.3);
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, t), n = Rides.DayOf(true, 9.0, 16.5, near);
            s_Check(Rides.AtStop(d, t, 6.9, 0.4) == Order.Hold && Rides.AtStop(d, t, 7.0, 0.5) == Order.Go && Rides.AtStop(d, t, 7.2, 0.1) == Order.Hold && Rides.AtStop(d, t, 7.3, 0.25) == Order.Go, w,
                    "at the stop: until 07:00, a late coach a quarter of an hour");
            s_Check(Rides.AtHill(d, t, 10.1, 0.5, true, true) == Order.Hold && Rides.AtHill(d, t, 14.0, 5.0, true, true) == Order.Hold && Rides.AtHill(d, t, 17.4, 8.0, true, true) == Order.Hold &&
                    Rides.AtHill(d, t, 17.5, 8.1, true, true) == Order.Go, w, "far away: at the lodge all day, then the last coach at 17:30");
            s_Check(Rides.AtHill(n, near, 8.8, 0.3, true, true) == Order.Go && Rides.AtHill(n, near, 12.0, 0.3, true, true) == Order.Go && Rides.AtHill(n, near, 12.6, 0.3, true, true) == Order.Hold, w,
                    "close by: another run while it is at the hill by 14:00");
            s_Check(Rides.AtHill(n, near, 13.9, 1.5, true, true) == Order.Hold && Rides.AtHill(n, near, 14.0, 1.6, true, true) == Order.Go && Rides.AtHill(n, near, 15.4, 1.0, true, true) == Order.Hold &&
                    !Rides.EarlyHome(d, t, 14.0) && Rides.Due(n, near, 14.0) && !Rides.Due(n, near, 15.4), w, "close by: a first ride home at 14:00, while it is back for the last one at 17:30");
            s_Check(Rides.AtHill(d, t, 10.5, 0.0, false, true) == Order.Remove && Rides.AtHill(n, near, 9.0, 0.0, false, true) == Order.Go && Rides.AtHill(d, t, 17.6, 0.0, false, true) == Order.Go, w,
                    "at a road end it never stands in the lane: it goes or it drives on");
            s_Check(Rides.AtHill(d, t, 19.0, 0.1, true, true) == Order.Hold && Rides.AtHill(d, t, 19.2, 0.3, true, true) == Order.Go, w, "a day ride that came hours late is still the last coach");
            s_Check(Rides.AtHill(d, t, 22.0, 0.0, true, false) == Order.Remove && Rides.AtHill(d, t, 1.0, 0.3, true, false) == Order.Remove && Rides.AtHill(d, t, 1.0, 0.1, true, true) == Order.Hold &&
                    Rides.AtHill(d, t, 1.0, 0.3, true, true) == Order.Go, w, "back from the last ride it goes, also in the night. With the last ride still to drive it drives it after midnight");
            s_Check(Rides.AtStop(d, t, 21.0, 0.4) == Order.Hold && Rides.AtStop(d, t, 21.0, 0.5) == Order.Go, w, "after the last ride home it stands half an hour, then drives up");
            s_Check(Rides.AtStop(d, t, 3.0, 1.0) == Order.Go && Rides.AtStop(d, t, 4.0, 1.0) == Order.Hold && Rides.AtStop(d, t, 6.0, 3.0) == Order.Hold, w,
                    "home at 03:00 it still gets to the hill before 05:00; at 04:00 it stays and takes the first ride");
            Rides.Day off = Rides.DayOf(false, 9.0, 16.5, t);
            s_Check(Rides.AtStop(off, t, 12.0, 0.25) == Order.Go && Rides.AtHill(off, t, 12.0, 0.0, true, true) == Order.Remove && !Rides.Due(off, t, 12.0), w, "the area closed: up to the hill and gone");
            s_Check(!Rides.Due(d, t, 4.9) && Rides.Due(d, t, 5.0) && Rides.Due(d, t, 7.0) && !Rides.Due(d, t, 10.0) && !Rides.Due(d, t, 17.4) && Rides.Due(d, t, 17.5) && Rides.Due(d, t, 17.9) &&
                    !Rides.Due(d, t, 18.0), w, "a missing coach: for a ride worth it, and as the last coach until 18:00");
        }

        private static void Jams()
        {
            const string w = "bus jams";
            s_Check(!Rides.LeavesTraffic(0.0, 0.0) && !Rides.LeavesTraffic(0.0, 0.99) && Rides.LeavesTraffic(0.0, 1.0), w, "in a queue it stays, after an hour on one spot it leaves the traffic");
            s_Check(!Rides.LeavesTraffic(0.09, 0.09) && Rides.LeavesTraffic(0.1, 0.1), w, "in a ring it leaves after 6 minutes");

            // A second coach for a morning run whose first one is lost: only while the learned way still fits.
            Rides.RideTimes t = Known(2.0, 2.0);
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, t);
            s_Check(Near(d.Start, 4.0, 0.01) && Rides.Due(d, t, 5.0), w, "lost after an hour: a new coach still makes the run");
            Rides.RideTimes late = Rides.AtLeast(t, false, 4.0, 5.0);
            s_Check(!Rides.Due(Rides.DayOf(true, 9.0, 16.5, late), late, 9.0), w, "lost at 09:00 after 5 h on the way: no second coach for that run");

            // The cars of a street: each waits for the one it is blocked by. A ring never moves, until its coach is out of the traffic.
            var random = new Random(421);
            int freed = 0, waited = 0, stuck = 0, early = 0;
            for (int round = 0; round < 2000; round++)
            {
                int cars = 3 + random.Next(20), coach = random.Next(cars);
                bool isRing = round % 2 == 0;
                int release = isRing ? -1 : random.Next(180);   // the minute the head of a queue drives on
                bool outOfTraffic = false, moving = false;
                int minute = 0, movedAt = -1;
                for (; minute < 600 && movedAt < 0; minute++)
                {
                    if (!outOfTraffic && Rides.LeavesTraffic(isRing ? minute / 60.0 : 0.0, minute / 60.0))
                    {
                        outOfTraffic = true;
                        early += minute < (isRing ? 6 : 60) ? 1 : 0;
                        freed += isRing ? 1 : 0;
                        waited += isRing ? 0 : 1;
                    }
                    moving = isRing ? outOfTraffic : minute >= release;   // the car behind the coach drives on, then the next one, up to the coach
                    if (moving)
                        movedAt = minute + (isRing ? cars : coach);
                }
                stuck += movedAt < 0 ? 1 : 0;
            }
            s_Check(freed == 1000 && waited > 500 && stuck == 0 && early == 0, w, $"1000 rings end by themselves, {freed} freed; of 1000 queues {waited} are longer than an hour; {stuck} coaches never move");
        }

        /// <summary>One stop for a week, a tick per clock minute, as SkiCoachSystem plays it.</summary>
        private static void Weeks()
        {
            const string w = "bus weeks";
            var random = new Random(420);
            int rides = 0, lastBuses = 0, loads = 0, lost = 0, early = 0, overStaid = 0, lateFirst = 0, firsts = 0, daysUp = 0, noLast = 0, wrongRemoved = 0, inLane = 0, longJams = 0, offDays = 0, offInRow = 0, tooLate = 0;
            const int cities = 400;
            for (int city = 0; city < cities; city++)
            {
                double way = 0.1 + 1.9 * random.NextDouble(), jam = 1.0 + 3.0 * random.NextDouble(), close = city % 5 == 0 ? 22.0 : 15.5 + 2.0 * random.NextDouble();
                bool canStand = city % 4 != 0, disturbed = city % 2 == 0;
                double Jam() => disturbed && random.Next(40) == 0 ? 2.0 + 10.0 * random.NextDouble() + 0.0 * longJams++ : 0.0;   // a queue it waits in: it is never lost there
                double Real(double hour) => Jam() + way * (hour < 10.0 && hour >= 2.0 ? 1.0 : 1.0 + (jam - 1.0) * (hour < 14.0 ? 0.5 : 1.0)) * (0.8 + 0.4 * random.NextDouble());
                Rides.RideTimes times = Rides.FromRoad(way * (0.7 + 0.6 * random.NextDouble()) * 182.0), first = times;
                int off = 0;
                bool there = false, atEnd = false, toStop = false, wentUp = false, lastLeft = false, broken = false, firstLeft = false, lastToCome = false, owed = false;
                double since = 0.0, arrives = 0.0, leftHour = double.NaN;
                for (int minute = 0; minute < 7 * 1440; minute++)
                {
                    double now = minute / 60.0, hour = now % 24.0;
                    if (minute % 1440 == 0)
                    {
                        daysUp += wentUp && !broken ? 1 : 0;
                        noLast += owed ? 1 : 0;   // a whole day later
                        owed = wentUp && !broken && !lastLeft;
                        if (owed && !(there && lastToCome))
                        {
                            noLast++;
                            owed = false;
                        }
                        wentUp = lastLeft = broken = firstLeft = false;
                        off = Rides.DayOf(true, 9.0, close, times).Runs ? 0 : off + 1;
                        offDays += off > 0 ? 1 : 0;
                        offInRow = Math.Max(offInRow, off);
                        if (off > 0)
                            times = Rides.Relax(times, first);
                    }
                    Rides.Day day = Rides.DayOf(true, 9.0, close, times);
                    if (disturbed && random.Next(3000) == 0)   // a load: the memory is gone, the coach stays
                    {
                        loads++;
                        broken = true;
                        leftHour = double.NaN;
                        lastToCome = owed = false;
                        since = now;
                        times = first = Rides.FromRoad(way * 182.0);
                        continue;
                    }
                    if (disturbed && there && random.Next(8000) == 0)   // the game took it
                    {
                        lost++;
                        if (!atEnd && !double.IsNaN(leftHour))
                        {
                            times = Rides.AtLeast(times, !toStop, leftHour, now - since);
                            tooLate += toStop && leftHour < 10.0 && hour < day.LastBus && Rides.Due(Rides.DayOf(true, 9.0, close, times), times, hour) && !Rides.EarlyHome(day, times, hour) &&
                                       hour + (now - since) + way * 0.5 > 14.0 + 0.02 ? 1 : 0;
                        }
                        broken = true;
                        there = owed = false;
                        continue;
                    }
                    if (!there)
                    {
                        if (!Rides.Due(day, times, hour))
                            continue;
                        there = toStop = true;
                        atEnd = false;
                        since = now;
                        leftHour = hour;
                        arrives = now + Real(hour);
                        lastToCome = hour >= day.Start && hour < day.LastBus;
                        lastLeft |= hour >= day.LastBus;
                        continue;
                    }
                    if (!atEnd)
                    {
                        if (now < arrives)
                            continue;
                        atEnd = true;
                        if (!double.IsNaN(leftHour))
                            times = Rides.Learn(times, !toStop, leftHour, now - since);
                        since = now;
                        wentUp |= !toStop && hour >= day.Start && hour < day.LastBus;
                        continue;
                    }
                    double stood = now - since;
                    Order order = toStop ? Rides.AtStop(day, times, hour, stood)
                        : Rides.AtHill(day, times, hour, stood, canStand, lastToCome);
                    wrongRemoved += toStop && order == Order.Remove ? 1 : 0;
                    inLane += !canStand && !toStop && order == Order.Hold ? 1 : 0;
                    overStaid += toStop && order == Order.Hold && hour >= day.FirstLeave && hour < day.LastBus && stood > Rides.MinStand + 0.02 ? 1 : 0;
                    if (order == Order.Hold)
                        continue;
                    if (order == Order.Remove)
                    {
                        noLast += owed ? 1 : 0;
                        there = owed = false;
                        continue;
                    }
                    if (toStop && !firstLeft && hour < 10.0 && hour >= day.Start && !disturbed && minute > 3 * 1440)
                    {
                        firstLeft = true;
                        firsts++;
                        lateFirst += hour > day.FirstLeave + 0.75 ? 1 : 0;
                    }
                    lastToCome = hour >= day.Start && hour < day.LastBus || toStop && lastToCome;
                    rides++;
                    early += !toStop && hour >= Rides.HomeFrom && hour < day.LastBus ? 1 : 0;
                    toStop = !toStop;
                    owed &= !toStop;
                    lastBuses += toStop && hour >= day.LastBus ? 1 : 0;
                    lastLeft |= toStop && hour >= day.LastBus;
                    atEnd = false;
                    since = now;
                    leftHour = hour;
                    arrives = now + Real(hour);
                }
            }
            s_Check(rides > 5000 && lastBuses > 1000 && loads > 200 && lost > 20 && firsts > 300 && daysUp > 1000 && early > 300, w,
                    $"{cities} weeks, {rides} rides, {early} early and {lastBuses} last coaches home, {loads} loads, {lost} lost, {firsts} first coaches, {daysUp} undisturbed days");
            s_Check(wrongRemoved == 0, w, $"removed at the stop {wrongRemoved} times");
            s_Check(inLane == 0, w, $"stood in the lane of a road end for {inLane} minutes");
            s_Check(overStaid == 0, w, $"a coach waits at the stop after its hour in {overStaid} minutes");
            s_Check(noLast == 0, w, $"{noLast} of {daysUp} days with a ride up have no last coach");
            s_Check(longJams > 100 && offInRow <= 1, w, $"{longJams} jams of 2 to 12 h on the way, {offDays} days without a coach after them, at most {offInRow} in a row");
            s_Check(tooLate == 0, w, $"{tooLate} new coaches for a run that comes too late");
            s_Check(lateFirst * 20 <= firsts, w, $"{lateFirst} of {firsts} first coaches leave more than 45 minutes late once the rides are learned");
        }
    }
}
