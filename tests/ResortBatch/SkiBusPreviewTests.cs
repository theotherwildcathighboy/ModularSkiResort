// A Ski Bus Stop on the cursor: when its roads are searched, which routes are worth a search, and the runs that a bus loses to a longer route.

using System;
using System.Collections.Generic;
using System.Linq;
using Line = SkiResortMod.Systems.SkiBusPreviewRules.Line;
using Preview = SkiResortMod.Systems.SkiBusPreviewRules;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using Routes = SkiResortMod.Systems.SkiBusRouteRules;

namespace ResortBatch
{
    public static class SkiBusPreviewTests
    {
        private const string W = "bus preview";

        public static void Run(Func<bool, string, string, bool> check)
        {
            check(Preview.SearchDue(false, false, false, 0f, 0f) && !Preview.SearchDue(true, false, false, 900f, 9f) && !Preview.SearchDue(false, true, true, 900f, 9f), W,
                  "the first place at once, never two batches, and no place twice");
            check(!Preview.SearchDue(false, false, true, 29f, 0.29f) && Preview.SearchDue(false, false, true, 30f, 0f) && Preview.SearchDue(false, false, true, 5f, 0.3f), W, "another street: after 30 m, or when the cursor rests");
            check(Preview.MostSearches == 7, W, "at most 7 roads in a batch");

            var near = new List<int>();
            Preview.Nearest(new[] { 0.9, double.NaN, 0.2, double.PositiveInfinity, 0.4 }, near);
            check(near.SequenceEqual(new[] { 2, 4 }), W, "the two routes that grow least");
            Preview.Nearest(new[] { double.NaN, 0.3 }, near);
            check(near.SequenceEqual(new[] { 1 }), W, "one that is full does not count");
            check(Preview.Minutes(0.0) == 5 && Preview.Minutes(0.01) == 5 && Preview.Minutes(0.375) == 25 && Preview.Minutes(1.52) == 90 && Preview.Minutes(double.PositiveInfinity) == 720, W, "minutes in steps of 5, never 0");

            int RunsOf(Rides.RideTimes t) => Rides.RunsUp(Rides.DayOf(true, 9.0, 16.5, t, true), t);
            Rides.RideTimes hour = Rides.FromRoad(Rides.DriveSecondsPerHour);
            check(RunsOf(Rides.FromRoad(0.5 * Rides.DriveSecondsPerHour)) == 3 && RunsOf(hour) == 2 && RunsOf(Rides.FromRoad(3.0 * Rides.DriveSecondsPerHour)) == 1 &&
                  RunsOf(Rides.FromRoad(11.0 * Rides.DriveSecondsPerHour)) == 0, W, $"runs a day by the ride: half an hour {RunsOf(Rides.FromRoad(0.5 * Rides.DriveSecondsPerHour))}, one hour {RunsOf(hour)}, three {RunsOf(Rides.FromRoad(3.0 * Rides.DriveSecondsPerHour))}");
            check(new Preview.Answer { Line = Line.Shares, Runs = 1, RunsBefore = 2 }.FewerRuns && !new Preview.Answer { Line = Line.Shares, Runs = 2, RunsBefore = 2 }.FewerRuns &&
                  !new Preview.Answer { Line = Line.Own, Runs = 0, RunsBefore = 2 }.FewerRuns, W, "the line about the runs only when there are fewer");

            // the count is the timetable's own: a bus that is at the hill goes down again for people exactly as often
            int wrong = 0, more = 0;
            var random = new Random(4312);
            for (int i = 0; i < 20000; i++)
            {
                Rides.RideTimes t = Rides.FromRoad((0.1 + 5.0 * random.NextDouble()) * Rides.DriveSecondsPerHour);
                t.UpLater = t.UpMorning * (1.0 + random.NextDouble() * 2.0);
                t.DownLater = t.DownMorning * (1.0 + random.NextDouble() * 2.0);
                Rides.Day d = Rides.DayOf(true, 9.0, 14.0 + 6.0 * random.NextDouble(), t, true);
                int runs = d.Runs ? 1 : 0;
                double leave = d.FirstLeave;
                for (double at = leave + t.Up(leave) + Rides.MinStand; d.Runs && Rides.Worth(d, t, at); at = leave + t.Up(leave) + Rides.MinStand)
                {
                    leave = at + t.Down(at) + Rides.MinStand;
                    runs++;
                }
                wrong += runs == Rides.RunsUp(d, t) ? 0 : 1;
                Rides.RideTimes longer = Routes.Scaled(t, 1.0 + random.NextDouble());
                more += Rides.RunsUp(Rides.DayOf(true, 9.0, d.LastBus - Rides.AfterClosing, longer, true), longer) > Rides.RunsUp(d, t) ? 1 : 0;
            }
            check(wrong == 0 && more == 0, W, $"20,000 days: {wrong} counts differ from the timetable, {more} longer routes have more runs");
        }
    }
}
