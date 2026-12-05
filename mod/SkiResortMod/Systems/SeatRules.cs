// Lodge seats (1.1 T345b): the pure rules behind the hub's "Lodge seats" fold. SkiDayLunchShareSystem reads each lodge's seats, the people
// inside and the park visitor counter inside its lunch job, and calls these on the main thread when it folds the result.
//   SeatDay           the ledger day the "fullest today" peak belongs to: it rolls at 05:00 with the day ledger (SkiResortDayRules.RollOf), and
//                     it is "since load" when the day began before the load (SkiResortDayRules.SinceLoad). Memory only, nothing saved.
//   PeakUpdate        the fullest moment: the highest people-inside count, and the first minute it was reached (a tie keeps the first).
//   VisitorsPerMonth  the number the Park Adventures district panel shows per building: this month's visitors plus last month's, weighted
//                     by the share of this month still to come (LeisureDistrictStatisticsUISystem.GetVisitorsPerMonth, 1.7.0f1:255-269).
//                     Vanilla's own counter (ParkVisitorCounter, saved by the game). No DLC type is read: the counter exists on every Park.
//   MonthsSinceStart  the same panel's clock: frames since the first frame over 262,144, plus the start offset (TimeData.TimeOffset).
//   ReadFresh,        r9 (test slot 3 H, Grand 86 in the fold vs 84 in the info panel, paused): the job's count is the buffer at its
//   Freshen           pass, and vanilla moves the buffer between passes. While paused the fold reads vanilla's own count fresh. The
//                     fullest moment stays a pass value (a paused read never raises it).
// Pure: no game types, so ResortBatch (SeatRulesTests) runs them.

using System;

namespace SkiResortMod.Systems
{
    /// <summary>The ledger day of the "fullest today" peaks.</summary>
    public struct SeatDay
    {
        public bool Armed;
        public long Start;
        public bool SinceLoad;

        /// <summary>One look at the clock. True when the peaks must be cleared: the first look after a load, a roll to the next ledger
        /// day, or a jump (time skip, backward step). <paramref name="nowStart"/> is SkiResortDayRules.DayStartFrame, and
        /// <paramref name="hoursIntoDay"/> is SkiResortDayRules.HoursIntoDay. SinceLoad stays true while the day that was running at the load goes on.</summary>
        public bool Step(long nowStart, double hoursIntoDay)
        {
            if (!Armed)
            {
                Armed = true;
                Start = nowStart;
                SinceLoad = SkiResortDayRules.SinceLoad(hoursIntoDay);
                return true;
            }
            if (SkiResortDayRules.RollOf(Start, nowStart) == SkiDayRoll.Same)
                return false;
            Start = nowStart;
            SinceLoad = false;
            return true;
        }
    }

    public static class SeatRules
    {
        /// <summary>The month length of the park visitor counter, in frames (the vanilla "month" is one game day).</summary>
        public const double MonthFrames = 262144.0;

        /// <summary>The people inside who are not skiers at lunch (town visitors and skiers not claimed by us). -1 = unknown.</summary>
        public static int Others(int inside, int skiers)
        {
            if (inside < 0 || skiers < 0)
                return -1;
            return Math.Max(0, inside - skiers);
        }

        /// <summary>Raises the peak when <paramref name="inside"/> beats it: strictly more than the peak, and more than 0 (an empty lodge
        /// has no fullest moment). A tie keeps the first minute. True when the peak moved.</summary>
        public static bool PeakUpdate(ref int fullest, ref int fullestMin, int inside, int minute)
        {
            if (inside <= 0 || inside <= fullest)
                return false;
            fullest = inside;
            fullestMin = minute;
            return true;
        }

        /// <summary>r9 (test slot 3 H): read the people inside fresh on the main thread now? Only while the simulation is paused
        /// (SimulationSystem.selectedSpeed 0): then nothing moves, no job writes the buffers (the read waits for nothing), and the info
        /// panel shows the buffer as it stands. While the simulation runs the fold keeps the lunch job's value (at most two passes old).</summary>
        public static bool ReadFresh(float selectedSpeed) => selectedSpeed == 0f;

        /// <summary>r9: a fresh read replaces the lunch job's numbers. <paramref name="freshInside"/> is vanilla's own count (the info
        /// panel's call), <paramref name="freshSkiers"/> the skiers as the job counts them (claimed and kept, never more than the people
        /// inside). The fullest moment is not touched: the buffer still holds claimed arrivals that the next pass trims, so a paused read
        /// could set a peak no pass reports, and it would stay for the day (r9 review 3). True when anything shown moved.</summary>
        public static bool Freshen(ref int inside, ref int skiers, int freshInside, int freshSkiers)
        {
            if (freshInside < 0)
                return false;
            int s = Math.Max(0, Math.Min(freshSkiers, freshInside));
            bool moved = inside != freshInside || skiers != s;
            inside = freshInside;
            skiers = s;
            return moved;
        }

        /// <summary>Months since the game's start, as the district statistics panel counts them (it also uses it for the counter's month).</summary>
        public static double MonthsSinceStart(uint frameIndex, uint firstFrame, float timeOffset)
        {
            return ((double)frameIndex - (double)firstFrame) / MonthFrames + (double)timeOffset;
        }

        /// <summary>The panel's "visitors per month": this month's count plus last month's x (1 - the share of this month gone, 0..1).
        /// vanilla rounds half to even (Math.Round(double)). The counter's own month (m_CurrentMonth) is the whole month it last rolled to.</summary>
        public static int VisitorsPerMonth(int currentMonthVisitors, int lastMonthVisitors, int counterMonth, double monthsSinceStart)
        {
            double gone = monthsSinceStart - counterMonth;
            gone = gone < 0.0 ? 0.0 : gone > 1.0 ? 1.0 : gone;
            return (int)Math.Round(currentMonthVisitors + lastMonthVisitors * (1.0 - gone));
        }
    }
}
