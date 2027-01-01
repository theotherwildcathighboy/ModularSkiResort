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
            HomeRides();
            Jams();
            Lateness();
            Weeks();
        }

        private static Rides.RideTimes Known(double up, double down, double later = 2.0) =>
            new Rides.RideTimes { UpMorning = up, UpLater = up * later, DownMorning = down, DownLater = down * later, Home = down * later * 2.0, Night = down * later };

        private static void Times()
        {
            const string w = "bus ride times";
            s_Check(Near(Rides.DriveSecondsPerHour, 182.04, 0.01), w, "an hour on the clock is 182 s of driving");
            s_Check(Rides.BackAt(0.6f, 0.3f, 200f) == 0.6f && Rides.BackAt(0.1f, 0.3f, 200f) == 0.3f && Near(Rides.BackAt(1f, 0.3f, 200f), 0.975, 0.001) && Rides.BackAt(1f, 1f, 6f) == 0.5f, w,
                    "after an accident: next to the wreck, never behind where it was, never at the end of the lane");
            Rides.RideTimes t = Rides.FromRoad(273.0);
            s_Check(t.Known && Near(t.UpMorning, 1.5, 0.01) && Near(t.Up(12.0), 3.0, 0.01) && Near(t.Down(9.99), 1.5, 0.01) && Near(t.Down(10.0), 3.0, 0.01) && Near(t.Down(14.0), 6.0, 0.01), w,
                    "273 s of road: 1.5 h in the morning, 3 h later in the day, 6 h home");
            s_Check(!default(Rides.RideTimes).Known && Rides.FromRoad(double.NaN).UpMorning == Rides.MinRide && Rides.FromRoad(-1.0).UpMorning == Rides.MinRide &&
                    Rides.FromRoad(1e9).Home == Rides.MaxRide, w, "no road search yet: not known. A senseless answer stays in 0.05 to 12 h");
            Rides.RideTimes l = Rides.Learn(t, true, 6.0, 2.5);
            s_Check(Near(l.UpMorning, 2.5, 0.01) && Near(Rides.Learn(l, true, 6.0, 1.5).UpMorning, 2.0, 0.01) && l.UpLater == t.UpLater && l.DownMorning == t.DownMorning && l.DownLater == t.DownLater && l.Home == t.Home, w,
                    "the first real ride up at 06:00 replaces only that guess, the next one moves it halfway");
            l = Rides.Learn(t, false, 17.5, 7.0);
            s_Check(Near(l.Home, 7.0, 0.01) && l.Night == t.Night && l.DownMorning == t.DownMorning && l.DownLater == t.DownLater && l.UpLater == t.UpLater, w, "a real ride home at 17:30 too");
            l = Rides.Learn(t, false, 23.0, 1.7);
            s_Check(Near(l.Down(23.0), 1.7, 0.01) && l.Down(16.0) == t.Down(16.0) && l.Down(19.99) == t.Down(19.99) && Near(t.Down(23.0), 3.0, 0.01), w,
                    "home at 23:00 in 1.7 h: that is the night's ride, 16:00 keeps its own expectation");
            l = Rides.Learn(Rides.Learn(Rides.Learn(t, true, 6.0, double.NaN), true, 6.0, double.PositiveInfinity), true, 6.0, -2.0);
            s_Check(l.UpMorning == t.UpMorning && !Rides.Learn(default, true, 6.0, 2.0).Known, w, "no number, no lesson; nothing to learn from before the first guess");
            l = Rides.Learn(t, true, 0.5, 6.0);
            s_Check(l.UpMorning == t.UpMorning && l.UpLater == t.UpLater, w, "the empty ride up after midnight teaches nothing");
            l = t;
            for (int i = 0; i < 20; i++)
                l = Rides.Learn(l, true, 6.0, 4.5);
            s_Check(Near(l.UpMorning, 4.5, 0.01) && l.Up(15.0) >= l.Up(6.0), w, "twenty equal rides: that ride, and the afternoon never reads shorter");
            l = Rides.Learn(Rides.FromRoad(367.0), false, 17.0, 3.0);
            s_Check(Near(l.Home, 3.0, 0.01), w, "a guess of 8.1 h and a real ride home of 3 h: the next evening counts with 3 h");
            l = Rides.Learn(Rides.Learn(l, false, 17.0, 9.0), false, 17.0, 9.0);
            double jammed = l.Home;
            for (int i = 0; i < 3; i++)
                l = Rides.Learn(l, false, 17.0, 3.0);
            s_Check(Near(jammed, 6.75, 0.01) && l.Home < 3.0 * 1.2, w, $"after two evenings with jams {jammed:F1} h, after three normal rides {l.Home:F1} h again");
            Rides.RideTimes game = Rides.FromRoad(509.0), jam = Rides.Learn(game, false, 0.8, 11.5);
            s_Check(Near(game.DownMorning, 2.8, 0.01) && Near(jam.DownMorning, 5.6, 0.01) && Rides.DayOf(true, 9.0, 22.0, jam).Runs && Near(Rides.DayOf(true, 9.0, 22.0, game).Start, 2.41, 0.01), w,
                    "11.5 h for a ride of 2.8 h: one ride doubles the time at most, and the stop runs the next day");
            Rides.RideTimes far = t;
            far.DownMorning = 12.0;
            Rides.RideTimes next = Rides.Relax(far, t);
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
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, t), n = Rides.DayOf(true, 9.0, 16.5, near), back = Rides.DayOf(true, 9.0, 16.5, t, nightAtStop: false);
            s_Check(Rides.AtStop(d, t, 6.9, 0.4, default) == Order.Hold && Rides.AtStop(d, t, 7.0, 0.5, default) == Order.Go && Rides.AtStop(d, t, 7.2, 0.1, default) == Order.Hold && Rides.AtStop(d, t, 7.3, 0.25, default) == Order.Go, w,
                    "at the stop: until 07:00, a late coach a quarter of an hour");
            Rides.Home none = default;
            s_Check(Rides.AtHill(d, t, 10.1, 0.5, true, true, none) == Order.Hold && Rides.AtHill(d, t, 17.4, 8.0, true, true, none) == Order.Hold && Rides.AtHill(d, t, 17.5, 8.1, true, true, none) == Order.Go && Rides.AtHill(d, t, 1.0, 0.3, true, false, none) == Order.Go &&
                    Rides.AtHill(back, t, 17.5, 8.1, true, true, none) == Order.Remove && Rides.AtHill(back, t, 1.0, 0.3, true, false, none) == Order.Remove, w,
                    "far away and nobody at the hill: at the lodge all day, at 17:30 down to its stop for the night. A coach that sleeps at the lodge is gone then");
            s_Check(Rides.AtHill(n, near, 8.8, 0.3, true, true, none) == Order.Go && Rides.AtHill(n, near, 12.0, 0.3, true, true, none) == Order.Go && Rides.AtHill(n, near, 12.6, 0.3, true, true, none) == Order.Hold, w,
                    "close by: another run while it is at the hill by 14:00");
            s_Check(Rides.AtHill(d, t, 10.5, 0.0, false, true, none) == Order.Remove && Rides.AtHill(n, near, 9.0, 0.0, false, true, none) == Order.Go, w, "at a road end it never stands in the lane: it goes or it drives on");
            Rides.People Of(int waiting, int coming, int aboard) => new Rides.People { Waiting = waiting, Coming = coming, Aboard = aboard, Seats = 80 };
            s_Check(Rides.AtStop(d, t, 7.5, 1.0, Of(0, 3, 10)) == Order.Hold && Rides.AtStop(d, t, 7.5, 1.0, Of(2, 0, 10)) == Order.Hold && Rides.AtStop(d, t, 7.5, 1.0, Of(5, 5, 80)) == Order.Go &&
                    Rides.AtStop(d, t, 7.5, 1.0, Of(0, 0, 10)) == Order.Go && Rides.AtStop(d, t, 8.49, 2.0, Of(0, 3, 10)) == Order.Hold && Rides.AtStop(d, t, 8.5, 2.0, Of(0, 3, 10)) == Order.Go &&
                    Rides.AtStop(d, t, 6.9, 1.0, Of(0, 0, 80)) == Order.Hold, w, "with people: from 07:00 on it waits for those on the way until 08:30, and leaves when it is full or all are aboard");
            s_Check(Rides.AtStop(d, t, 8.49, 2.0, Of(0, 0, 1), false) == Order.Hold && Rides.AtStop(d, t, 8.5, 2.0, Of(0, 0, 1), false) == Order.Go && Rides.AtStop(d, t, 7.0, 1.0, Of(0, 0, 80), false) == Order.Go &&
                    Rides.AtStop(d, t, 7.0, 1.0, new Rides.People { Aboard = 1, Seats = 80, Fetch = 1 }, false) == Order.Go, w,
                    "the first run of a day waits with free seats until 08:30, unless somebody waits at the hill");
            s_Check(Near(Rides.LatestLeave(d, t, 9.5), 11.0, 0.01) && Near(Rides.LatestLeave(d, t, 11.0), 11.0, 0.01), w, "it never waits so long that two hours of skiing are lost");
            s_Check(Rides.AtHill(n, near, 9.5, 0.5, true, false, none) == Order.Hold && !Rides.Due(n, near, 9.5, true, false, none) && Rides.Due(n, near, 9.5, false, false, none) && Rides.Due(n, near, 9.5, true, true, none), w,
                    "a later run only when somebody asks, the first one always");
            s_Check(Rides.AtStop(back, t, 21.0, 0.4, default) == Order.Hold && Rides.AtStop(back, t, 21.0, 0.5, default) == Order.Go, w, "asleep at the lodge: after the last ride home it stands half an hour, then drives up");
            s_Check(Rides.AtStop(back, t, 3.0, 1.0, default) == Order.Go && Rides.AtStop(back, t, 4.0, 1.0, default) == Order.Hold && Rides.AtStop(back, t, 6.0, 3.0, default) == Order.Hold, w,
                    "home at 03:00 it still gets to the hill before 05:00; at 04:00 it stays and takes the first ride");
            Rides.Day off = Rides.DayOf(false, 9.0, 16.5, t);
            s_Check(Rides.AtStop(off, t, 12.0, 0.25, default) == Order.Go && Rides.AtHill(off, t, 12.0, 0.0, true, true, none) == Order.Remove && !Rides.Due(off, t, 12.0, false, true, none), w, "the area closed: up to the hill and gone");
            Rides.RideTimes slow = t;
            slow.UpMorning = 9.0;
            Rides.Day tooFar = Rides.DayOf(true, 9.0, 16.5, slow);
            s_Check(!tooFar.Runs && Rides.AtHill(tooFar, slow, 15.9, 0.3, true, true, Up(2, 2, 5, 0.3)) == Order.Hold && Rides.CallsAll(tooFar, slow, 17.5, Up(2, 0, 5, 1.9)) && Rides.AtHill(tooFar, slow, 17.5, 1.9, true, true, Up(7, 0, 0, 1.9)) == Order.Go &&
                    Rides.AtHill(tooFar, slow, 15.9, 0.3, true, true, none) == Order.Remove, w, "a ride up of 9 hours: no more run, but its guests still get home");
            Rides.RideTimes jammed = t;
            jammed.DownMorning = 7.5;
            jammed.UpMorning = 3.7;
            s_Check(!Rides.DayOf(true, 9.0, 11.5, jammed).Runs && Rides.DayOf(true, 9.0, 11.5, jammed, true).Runs && !Rides.DayOf(true, 9.0, 11.5, jammed, true, false).Runs, w,
                    "a jammed empty ride down does not count for a coach that spent the night at the stop. Without a coach the day has no run, and the times relax");
            s_Check(d.NightAtStop && Rides.AtStop(d, t, 22.0, 1.0, default) == Order.Hold && Rides.AtStop(d, t, 3.0, 6.0, default) == Order.Hold && Rides.AtStop(d, t, d.FirstLeave, 10.0, default) == Order.Go, w,
                    "the night at the stop, until the first run up");
            Rides.People skis = new Rides.People { Up = 1 }, fetched = new Rides.People { Up = 1, Fetch = 1 }, far = new Rides.People { Asking = 3, Far = 3 };
            s_Check(Rides.Parks(d, t, 7.0, false, default) && Rides.Parks(d, t, 7.0, false, skis) && Rides.Parks(d, t, 8.4, false, skis) && !Rides.Parks(d, t, 8.5, false, skis) && !Rides.Parks(d, t, 7.0, false, fetched) && !Rides.Parks(d, t, 7.0, false, far), w,
                    "the first run never leaves empty at 07:00. It goes at 08:30 for a guest who still skis at the hill, at once for one who waits there, and for people at another stop of its route");
            s_Check(Rides.Parks(d, t, 12.0, true, default) && Rides.Parks(d, t, 12.0, false, default) && !Rides.Parks(d, t, 12.0, true, Of(0, 1, 0)) && !Rides.Parks(d, t, 12.0, true, new Rides.People { Up = 1 }) &&
                    !Rides.Parks(d, t, 18.0, true, default) && !Rides.Parks(back, t, 12.0, true, default) && !Rides.Parks(off, t, 12.0, true, default), w, "nobody up and nobody waiting after the first run: it parks at the stop, and no empty ride up");
            s_Check(!Rides.Due(d, t, 4.9, false, true, none) && Rides.Due(d, t, 5.0, false, true, none) && Rides.Due(d, t, 7.0, false, true, none) && !Rides.Due(d, t, 10.0, false, true, none) && !Rides.Due(d, t, 17.5, false, true, none), w,
                    "a missing coach, nobody at the hill: only for a ride up that is worth it");
        }

        /// <summary>Guests at the hill: ready for home, of these not aboard yet, still skiing, and how long the first one is ready.</summary>
        private static Rides.Home Up(int ready, int waiting, int skiing, double longest) => new Rides.Home { Ready = ready, Waiting = waiting, Skiing = skiing, Seats = 80, Longest = longest };

        private static void HomeRides()
        {
            const string w = "bus way home";
            Rides.RideTimes t = Known(1.5, 1.5), near = Known(0.3, 0.3);
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, t), back = Rides.DayOf(true, 9.0, 16.5, t, nightAtStop: false), n = Rides.DayOf(true, 9.0, 16.5, near), night = Rides.DayOf(true, 9.0, 22.0, t);
            s_Check(Rides.AtHill(d, t, 15.0, 3.0, true, false, Up(12, 0, 0, 0.1)) == Order.Go && Rides.AtHill(d, t, 11.0, 0.3, true, false, Up(1, 0, 0, 0.0)) == Order.Go, w, "everybody up is aboard: it leaves at once, not at 17:30");
            s_Check(Rides.AtHill(d, t, 15.0, 0.1, true, false, Up(12, 12, 0, 0.1)) == Order.Hold && Rides.AtHill(d, t, 15.0, 0.25, true, false, Up(12, 0, 0, 0.3)) == Order.Go, w, "just arrived: a quarter of an hour to get on");
            s_Check(Rides.AtHill(d, t, 15.0, 3.0, true, false, Up(12, 0, 1, 2.0)) == Order.Hold && Rides.AtHill(d, t, 17.6, 3.0, true, false, Up(12, 0, 1, 7.9)) == Order.Hold && Rides.AtHill(d, t, 17.6, 3.0, true, false, Up(13, 0, 0, 7.9)) == Order.Go, w,
                    "far away the last ride waits for everybody who still skis, also after 17:30");
            s_Check(Rides.CallsAll(d, t, 17.6, Up(12, 0, 1, 0.1)) && !Rides.CallsAll(d, t, 17.4, Up(12, 0, 1, 0.1)) && Rides.CallAfter + Rides.CallHold <= Rides.MostHomeWait, w, "and after 17:30 it calls them at once");
            s_Check(Rides.CallsAll(d, t, 12.0, Up(1, 0, 5, 3.0)) && !Rides.CallsAll(d, t, 12.0, Up(1, 0, 5, 2.9)) && !Rides.CallsAll(d, t, 12.0, Up(1, 0, 0, 3.0)) && !Rides.CallsAll(d, t, 12.0, Up(0, 0, 5, 0.0)) &&
                    !Rides.CallsAll(n, near, 12.0, Up(1, 0, 5, 3.0)) && Rides.CallsAll(n, near, 17.0, Up(1, 0, 5, 3.0)), w, "one ride home for all: after 3 hours of waiting the day of the others ends, not while the coach can come back for them");
            Rides.RideTimes taughtFar = t, taughtNear = near, taughtNext = Known(0.1, 0.1);
            taughtFar.Learned = taughtNear.Learned = taughtNext.Learned = Rides.RideTimes.HomeBit;
            s_Check(Rides.EveningSeats(near, 80) == 80 && Rides.EveningSeats(taughtNear, 80) == 160 && Rides.EveningSeats(taughtFar, 80) == 80 && Rides.EveningSeats(taughtNext, 80) == 320, w,
                    "no more guests than the evening takes home: one load until the way home is known, 2 loads at 1.2 hours, 1 at 6 hours, 4 at 24 minutes");
            s_Check(Rides.AtHill(n, near, 14.0, 3.0, true, false, Up(2, 0, 9, 0.9)) == Order.Hold && Rides.AtHill(n, near, 14.0, 3.0, true, false, Up(2, 0, 9, 1.0)) == Order.Go && Rides.AtHill(n, near, 16.0, 1.0, true, false, Up(2, 0, 9, 1.0)) == Order.Hold, w,
                    "close by the first ones wait an hour, while the coach is back for the others by 17:30");
            s_Check(Rides.AtHill(d, t, 12.0, 3.0, true, false, Up(80, 0, 9, 0.1)) == Order.Go, w, "full: it goes");
            s_Check(Rides.AtHill(d, t, 12.0, 3.0, true, false, Up(12, 0, 5, Rides.MostHomeWait + Rides.LastHomeHold)) == Order.Go && Rides.AtHill(d, t, 12.0, 3.0, true, false, Up(12, 1, 5, Rides.MostHomeWait + Rides.LastHomeHold)) == Order.Hold &&
                    Rides.AtHill(d, t, 12.0, 3.0, true, false, Up(12, 0, 5, Rides.MostHomeWait)) == Order.Hold && Rides.AtHill(n, near, 12.0, 3.0, true, false, Up(12, 0, 5, Rides.MostHomeWait)) == Order.Go &&
                    !Rides.GoesHome(d, t, 12.0, Up(0, 0, 5, 9.0)), w, "the first guest has waited 8 hours: it leaves without those who still ski, half an hour later when it cannot be back for them soon, but not without the one on his way to it");
            s_Check(!Rides.EndsWait(7.99, false, false) && Rides.EndsWait(8.0, false, false) && Rides.EndsWait(8.0, false, true) && Rides.EndsWait(8.0, true, false) && !Rides.EndsWait(8.0, true, true) &&
                    !Rides.EndsWait(9.0, true, true) && Rides.EndsWait(Rides.MostHomeWait + Rides.LeavesWithin, true, true), w, "after 8 hours a guest goes his own way, but not from a bus that can drive. Not even such a bus keeps him for good");
            s_Check(Rides.AtHill(d, t, 17.6, 0.3, true, false, Up(0, 0, 4, 0.0)) == Order.Hold && Rides.AtHill(d, t, 2.0, 0.3, true, false, Up(0, 0, 4, 0.0)) == Order.Hold && Rides.AtHill(d, t, 2.0, 0.3, true, false, Up(1, 0, 3, 0.0)) == Order.Hold && Rides.CallsAll(d, t, 2.0, Up(1, 0, 3, 0.0)), w,
                    "after hours it stays for the guests who are still up, and calls them");
            s_Check(Rides.AtHill(night, t, 18.0, 9.0, true, false, Up(3, 0, 20, 0.2)) == Order.Hold && !Rides.CallsAll(night, t, 22.9, Up(3, 0, 20, 0.2)) && Rides.CallsAll(night, t, 23.0, Up(3, 0, 20, 0.2)), w, "night skiing until 22:00: the last call is at 23:00");
            Rides.Day off = Rides.DayOf(false, 9.0, 16.5, t);
            s_Check(Rides.AtHill(off, t, 12.0, 1.0, true, false, Up(5, 0, 9, 0.1)) == Order.Hold && Rides.CallsAll(off, t, 12.0, Up(5, 0, 9, 0.1)) && Rides.AtHill(off, t, 12.0, 1.0, true, false, Up(14, 0, 0, 0.5)) == Order.Go, w, "the area closes early: all are called, and it leaves with all of them");
            s_Check(Rides.AtHill(d, t, 15.0, 0.1, false, false, Up(3, 3, 0, 0.5)) == Order.Hold && Rides.AtHill(d, t, 15.0, 0.1, false, false, Up(3, 0, 0, 0.5)) == Order.Go && Rides.AtHill(d, t, 15.0, 0.1, false, false, Up(3, 1, 4, 0.5)) == Order.Hold &&
                    Rides.AtHill(d, t, 15.0, 0.25, false, false, Up(3, 1, 4, 0.5)) == Order.Go && Rides.AtHill(d, t, 15.0, 0.1, false, false, Up(3, 3, 4, 0.5)) == Order.Remove, w,
                    "at a road end it takes who stands there in a quarter of an hour, and never waits for the others");
            s_Check(Rides.Due(d, t, 15.0, true, false, Up(3, 3, 0, 0.0)) && Rides.Due(d, t, 3.0, true, false, Up(3, 3, 0, 0.0)) && Rides.Due(off, t, 12.0, true, false, Up(3, 3, 0, 0.0)) && !Rides.Due(d, t, 15.0, true, false, Up(3, 3, 2, 5.9)) && Rides.Due(d, t, 15.0, true, false, Up(3, 3, 2, 6.0)) &&
                    !Rides.Due(d, t, 3.0, true, false, Up(0, 0, 2, 0.0)), w, "a missing coach comes for people who wait, at any hour, also in a closed area");
            Rides.People fetch = new Rides.People { Seats = 80, Fetch = 3 }, both = new Rides.People { Seats = 80, Fetch = 3, Coming = 2 };
            s_Check(Rides.AtStop(back, t, 20.0, 0.1, fetch) == Order.Hold && Rides.AtStop(back, t, 20.0, 0.25, fetch) == Order.Go && Rides.AtStop(d, t, 4.5, 0.25, fetch) == Order.Go && Rides.AtStop(d, t, 7.5, 0.5, both) == Order.Hold &&
                    Rides.AtStop(d, t, 22.0, 0.25, fetch) == Order.Go, w, "at the stop with people left at the hill: up again after a quarter of an hour, also in the night");
            both.Coming = 1;
            Rides.People far = new Rides.People { Seats = 80, Fetch = 3, OnWay = 1 };
            s_Check(Rides.AtStop(d, t, d.LastBus + 0.1, 0.25, both) == Order.Go && Rides.AtStop(d, t, d.LastBus + 0.1, 0.25, far) == Order.Go && Rides.AtStop(d, t, d.LastBus + 0.1, 0.1, both) == Order.Hold, w,
                    "after the last bus the guests at the hill come first, also with one person on the way to a stop");
            s_Check(Rides.AtStop(d, t, d.Start - 0.1, 0.25, both) == Order.Hold && Rides.AtStop(d, t, d.LastBus + 0.1, 5.0, new Rides.People { Seats = 80, Coming = 1 }) == Order.Hold, w,
                    "before the first run that person rides along. With nobody at the hill the bus stays");
            s_Check(Rides.SkisStill(15.4, 16.5) && !Rides.SkisStill(15.6, 16.5) && !Rides.SkisStill(1.0, 16.5) && !Rides.SkisStill(23.0, 22.0), w, "off the coach for an hour of skiing or more, else he rides back");
        }

        private static void Jams()
        {
            const string w = "bus jams";
            s_Check(!Rides.LeavesTraffic(0.0, 0.0) && !Rides.LeavesTraffic(0.0, 0.99) && Rides.LeavesTraffic(0.0, 1.0), w, "in a queue it stays, after an hour on one spot it leaves the traffic");
            s_Check(!Rides.LeavesTraffic(0.09, 0.09) && Rides.LeavesTraffic(0.1, 0.1), w, "in a ring it leaves after 6 minutes");

            // A second coach for a morning run whose first one is lost: while the way still fits.
            Rides.RideTimes t = Known(2.0, 2.0);
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, t);
            s_Check(Near(d.Start, 4.0, 0.01) && Rides.Due(d, t, 5.0, false, true, default), w, "lost after an hour: a new coach still makes the run");
            s_Check(!Rides.Due(d, t, 9.0, false, true, default), w, "lost at 09:00: no second coach for that run");
            s_Check(Rides.AccidentStand < 14400.0 / SkiDayRules.FramesPerHour && Rides.MostMissing > 14400.0 / SkiDayRules.FramesPerHour, w,
                    "the replacement takes over before the game removes the wreck, and a coach without its parts goes later than any wreck");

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

        private sealed class Guest
        {
            public double Came, Until, ReadyAt;   // at the hill, the end of his skiing, and since when he is ready for home
            public bool Aboard, Quiet, Called;    // Quiet: nothing went wrong while he was up. Called: his day ended for the coach
        }

        /// <summary>When the hub speaks of a traffic jam.</summary>
        private static void Lateness()
        {
            const string w = "bus late";
            bool Stuck(double rode, double learned) => Rides.IsStuck(rode, learned, taught: true);
            s_Check(!Stuck(0.5, 0.3) && !Stuck(1.2, 0.3) && Stuck(1.3, 0.3) && !Stuck(3.0, 2.1) && Stuck(3.2, 2.1) && !Stuck(5.9, 4.0) && Stuck(6.0, 4.0), w,
                    "an hour more than the ride takes as a rule, and half as much again");
            s_Check(!Rides.IsStuck(2.2, 0.3, false) && Rides.IsStuck(2.4, 0.3, false) && !Rides.IsStuck(5.2, 2.1, false) && Rides.IsStuck(5.3, 2.1, false), w, "a normal ride of twice the guess is no jam before a ride has taught its hours");
            Rides.RideTimes guess = Rides.FromRoad(400.0), up = Rides.Learn(guess, true, 7.0, 3.0), night = Rides.Learn(guess, false, 21.0, 3.0);
            s_Check(!guess.Taught(true, 7.0) && up.Taught(true, 7.0) && !up.Taught(true, 11.0) && !up.Taught(false, 7.0) && !up.Taught(false, 16.0) && night.Learned == Rides.RideTimes.BitOf(false, 21.0) && night.Taught(false, 21.0), w, "each part of the day has its own lesson");
            Rides.RideTimes t = Rides.FromRoad(2.1 * 182.0);
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, t, true), off = Rides.DayOf(false, 9.0, 16.5, t, true);
            s_Check(Rides.LosesDay(d, 9.0, false, false, true, false) && Rides.LosesDay(d, 11.5, false, false, false, true) && Rides.LosesDay(d, 22.0, false, false, false, true), w, "the bus came too late: no run today, until midnight");
            s_Check(!Rides.LosesDay(d, 9.0, true, false, true, false) && !Rides.LosesDay(d, 9.0, false, true, true, true) && !Rides.LosesDay(d, 11.0, false, false, false, false) && !Rides.LosesDay(d, 2.0, false, false, true, false) && !Rides.LosesDay(off, 9.0, false, false, true, false), w,
                    "not after a first run, with a run that still comes, without a late bus, in the night, or while the ski area is closed");
        }

        /// <summary>One stop for a week, a tick per clock minute, as SkiCoachSystem plays it, with its guests from the hill to their stop.</summary>
        private static void Weeks()
        {
            const string w = "bus weeks";
            var random = new Random(420);
            int rides = 0, homeRides = 0, emptyDown = 0, loads = 0, lost = 0, overStaid = 0, lateFirst = 0, firsts = 0, wrongRemoved = 0, inLane = 0, longJams = 0, offDays = 0, offInRow = 0;
            int guests = 0, byCoach = 0, ownWay = 0, quietOwnWay = 0, back = 0, leftWithLoad = 0, idle = 0, still = 0, quietLate = 0, called = 0, shortDay = 0, parked = 0, emptyUp = 0;
            const int cities = 400;
            for (int city = 0; city < cities; city++)
            {
                double way = 0.1 + 1.9 * random.NextDouble(), jam = 1.0 + 3.0 * random.NextDouble(), close = city % 5 == 0 ? 22.0 : 15.5 + 2.0 * random.NextDouble();
                bool canStand = city % 4 != 0, disturbed = city % 2 == 0, big = city % 7 == 0;
                double Jam() => disturbed && random.Next(40) == 0 ? 2.0 + 10.0 * random.NextDouble() + 0.0 * longJams++ : 0.0;   // a queue it waits in: it is never lost there
                double Real(double hour) => Jam() + way * (hour < 10.0 && hour >= 2.0 ? 1.0 : 1.0 + (jam - 1.0) * (hour < 14.0 ? 0.5 : 1.0)) * (0.8 + 0.4 * random.NextDouble());
                Rides.RideTimes times = Rides.FromRoad(way * (0.7 + 0.6 * random.NextDouble()) * 182.0), first = times;
                int off = 0, riding = 0;   // riding: on the way up
                bool there = false, atEnd = false, toStop = false, firstLeft = false, ranUp = false;
                double since = 0.0, arrives = 0.0, leftHour = double.NaN;
                var up = new System.Collections.Generic.List<Guest>();
                for (int minute = 0; minute < 8 * 1440; minute++)
                {
                    double now = minute / 60.0, hour = now % 24.0;
                    if (minute % 1440 == 0)
                    {
                        firstLeft = ranUp = false;
                        off = Rides.DayOf(true, 9.0, close, times, there).Runs ? 0 : off + 1;
                        offDays += off > 0 ? 1 : 0;
                        offInRow = Math.Max(offInRow, off);
                        if (off > 0)
                            times = Rides.Relax(times, first);
                    }
                    bool open = minute < 7 * 1440;   // the eighth day is closed: everybody must be home at its end
                    Rides.Day day = Rides.DayOf(open, 9.0, close, times, there);
                    if (disturbed && random.Next(3000) == 0)   // a load: the memory is gone, the coach and its people stay
                    {
                        loads++;
                        leftHour = double.NaN;
                        ranUp = hour >= Rides.MorningEnds;
                        since = now;
                        times = first = Rides.FromRoad(way * 182.0);
                        foreach (Guest g in up)
                            g.Quiet = false;
                        continue;
                    }
                    if (disturbed && there && random.Next(8000) == 0)   // the game took it
                    {
                        lost++;
                        foreach (Guest g in up)
                            g.Quiet = false;
                        up.RemoveAll(g => g.Aboard);   // off at their stop
                        there = false;
                        riding = 0;
                        continue;
                    }
                    int ready = 0, waiting = 0, skiing = 0;
                    double longest = 0.0;
                    for (int i = up.Count - 1; i >= 0; i--)
                    {
                        Guest g = up[i];
                        if (now < g.Until)
                        {
                            skiing++;
                            continue;
                        }
                        if (g.ReadyAt == 0.0)
                            g.ReadyAt = now;
                        if (g.Aboard && !(atEnd && !toStop))
                            continue;   // on the road home
                        if (!g.Aboard && now - g.ReadyAt >= Rides.MostHomeWait)
                        {
                            ownWay++;
                            quietOwnWay += g.Quiet ? 1 : 0;
                            up.RemoveAt(i);
                            continue;
                        }
                        ready++;
                        waiting += g.Aboard ? 0 : 1;
                        longest = Math.Max(longest, now - g.ReadyAt);
                    }
                    var home = new Rides.Home { Ready = ready, Waiting = waiting, Skiing = skiing, Seats = 80, Longest = longest };
                    bool asked = way < 0.7 && hour > 6.0 && hour < 13.0;
                    if ((!there || atEnd && !toStop) && Rides.CallsAll(day, times, hour, home))
                    {
                        foreach (Guest g in up)
                        {
                            if (g.Called || now >= g.Until || now - g.Came < SkiDayRules.MinStayHours)
                                continue;
                            g.Called = true;
                            g.Until = Math.Min(g.Until, now + 0.1 + 0.6 * random.NextDouble());   // to the end of his run, or of his lunch
                            called++;
                        }
                    }
                    if (!there)
                    {
                        if (!Rides.Due(day, times, hour, ranUp, asked, home))
                            continue;
                        there = toStop = true;
                        atEnd = false;
                        since = now;
                        leftHour = hour;
                        arrives = now + Real(hour);
                        riding = 0;
                        Board(up, now);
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
                        if (toStop)
                        {
                            foreach (Guest g in up)
                                if (g.Aboard)
                                {
                                    byCoach++;
                                    shortDay += g.Called && g.Until - g.Came < SkiDayRules.MinStayHours ? 1 : 0;
                                    quietLate += g.Quiet && now - g.ReadyAt > 14.0 ? 1 : 0;
                                }
                            up.RemoveAll(g => g.Aboard);
                            continue;
                        }
                        bool skis = open && Rides.SkisStill(hour, close);
                        for (int i = 0; i < riding; i++)
                        {
                            guests++;
                            back += skis ? 0 : 1;
                            up.Add(new Guest { Came = now, Quiet = !disturbed, Aboard = !skis, Until = skis ? now + Math.Max(0.2, Math.Min(2.0 + 6.0 * random.NextDouble(), close - hour + 0.3)) : now });
                        }
                        riding = 0;
                        continue;
                    }
                    if (toStop && Rides.Parks(day, times, hour, ranUp, new Rides.People { Coming = asked || !ranUp && hour + times.Up(hour) <= day.LastArrive ? 1 : 0, Up = up.Count }))
                    {
                        since = now;
                        parked++;
                        continue;
                    }
                    double stood = now - since;
                    if (!toStop && (canStand || Rides.GoesHome(day, times, hour, home)))
                        Board(up, now);
                    waiting = 0;
                    foreach (Guest g in up)
                        waiting += now >= g.Until && !g.Aboard ? 1 : 0;
                    home.Waiting = waiting;
                    Order order = toStop ? Rides.AtStop(day, times, hour, stood, new Rides.People { Seats = 80, Fetch = ready })
                        : Rides.AtHill(day, times, hour, stood, canStand, asked || !ranUp && day.Runs && hour >= day.Start && hour < day.LastBus, home);
                    wrongRemoved += toStop && order == Order.Remove ? 1 : 0;
                    leftWithLoad += order == Order.Remove && ready > waiting ? 1 : 0;
                    inLane += !canStand && !toStop && order == Order.Hold && (ready == 0 || stood > Rides.MinStand + 0.02) ? 1 : 0;
                    idle += !toStop && order == Order.Hold && ready > 0 && skiing == 0 && stood > Rides.MinStand + 0.02 ? 1 : 0;
                    overStaid += toStop && order == Order.Hold && hour >= day.FirstLeave && hour < day.LastBus && stood > Rides.MinStand + 0.02 ? 1 : 0;
                    if (order == Order.Hold)
                        continue;
                    if (order == Order.Remove)
                    {
                        there = false;
                        continue;
                    }
                    if (toStop && !firstLeft && hour < 10.0 && hour >= day.Start && !disturbed && minute > 3 * 1440 && ready == 0 && skiing == 0)
                    {
                        firstLeft = true;
                        firsts++;
                        lateFirst += hour > day.FirstLeave + 0.75 ? 1 : 0;
                    }
                    rides++;
                    if (toStop)
                    {
                        bool byDay = day.Runs && hour >= day.Start && hour < day.LastBus;
                        riding = byDay && hour + times.Up(hour) <= day.LastArrive ? Math.Max(0, Math.Min(big ? 40 + random.Next(41) : random.Next(25), Rides.EveningSeats(times, 80) - up.Count)) : 0;
                        emptyUp += ranUp && riding == 0 && up.Count == 0 && !asked && day.Runs ? 1 : 0;
                        ranUp |= byDay;
                    }
                    else if (ready > waiting)
                        homeRides++;
                    else
                        emptyDown += asked || !ranUp || up.Count == 0 && (hour >= day.LastBus || hour < day.Start) ? 0 : 1;   // down to its stop for the night
                    toStop = !toStop;
                    atEnd = false;
                    since = now;
                    leftHour = hour;
                    arrives = now + Real(hour);
                }
                still += up.Count;
            }
            s_Check(rides > 5000 && homeRides > 1500 && loads > 200 && lost > 20 && firsts > 300 && guests > 20000, w,
                    $"{cities} weeks, {rides} rides, {homeRides} with people home, {loads} loads, {lost} lost, {firsts} first coaches, {guests} guests");
            s_Check(still == 0, w, $"{still} of {guests} guests are still at the hill a day after the last one came");
            s_Check(quietOwnWay == 0 && ownWay * 50 < guests, w, $"{byCoach} home by coach, {ownWay} waited 8 hours and go another way, {quietOwnWay} of these without a load, a jam or a lost coach; {back} came too late to ski and rode back");
            s_Check(quietLate == 0, w, $"{quietLate} undisturbed guests are home more than 14 hours after their skiing");
            s_Check(called > 100 && shortDay == 0, w, $"{called} guests are called to the coach before their day is over, {shortDay} of them with less than 2 hours of skiing");
            s_Check(idle == 0, w, $"with everybody aboard the coach stands for {idle} minutes too long");
            s_Check(emptyDown == 0 && emptyUp == 0 && parked > 1000, w, $"{emptyDown} empty rides home and {emptyUp} empty rides up that nobody asked for, parked at the stop by day for {parked / 60} hours");
            s_Check(wrongRemoved == 0 && leftWithLoad == 0, w, $"removed at the stop {wrongRemoved} times, with people in it {leftWithLoad} times");
            s_Check(inLane == 0, w, $"stood in the lane of a road end for {inLane} minutes");
            s_Check(overStaid == 0, w, $"a coach waits at the stop after its hour in {overStaid} minutes");
            s_Check(longJams > 100 && offInRow <= 1, w, $"{longJams} jams of 2 to 12 h on the way, {offDays} days without a coach after them, at most {offInRow} in a row");
            s_Check(lateFirst * 20 <= firsts, w, $"{lateFirst} of {firsts} first coaches leave more than 45 minutes late once the rides are learned");
        }

        /// <summary>Who waits at the hill takes a seat.</summary>
        private static void Board(System.Collections.Generic.List<Guest> up, double now)
        {
            int aboard = 0;
            foreach (Guest g in up)
                aboard += g.Aboard ? 1 : 0;
            foreach (Guest g in up)
            {
                if (g.Aboard || now < g.Until || aboard >= 80)
                    continue;
                g.Aboard = true;
                aboard++;
            }
        }
    }
}
