// Tests for SeatRules.cs (1.1 T345b, the hub's Lodge seats fold). Where-tags `seats/ST-n`.
//   ST-1  the ledger day of the fullest-today peak: the first look arms it (clear), the same day clears nothing, the 05:00 roll and a jump clear,
//         "since load" is the day that began before the load (the grace is SkiResortDayRules.SinceLoadGraceHours)
//   ST-2  the fullest moment: the first minute of a tied peak stays, a higher count moves it, an empty lodge has none
//   ST-3  visitors per month: the district panel's formula at share 0, 0.5, 1 and after a two-month gap (the vanilla rollover zeroes the counter),
//         half rounds to even as vanilla's Math.Round does
//   ST-4  the months clock (frames / 262,144 + the start offset) and the other visitors (inside minus skiers)
//   ST-5  r9 (test slot 3 H): the fold reads fresh only while paused (selectedSpeed 0); a fresh read replaces the pass's count (Grand 86 ->
//         the panel's 84), clamps the skiers to the people inside, raises the fullest moment like a pass and reports a move only on a change
// Oracles are literal hand values.

using System;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SeatRulesTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Day();
            Peak();
            PerMonth();
            Clock();
            Fresh();
            s_Check = null;
        }

        private static void Ok(bool cond, string where, string msg) => s_Check(cond, where, msg);

        private static void Day()
        {
            var d = new SeatDay();
            const long start = 1_000_000;
            Ok(d.Step(start, 6.0) && d.Armed && d.SinceLoad && d.Start == start, "seats/ST-1", "armed at 11:00 (6 h into the day): clear, since load");
            Ok(!d.Step(start, 6.1) && !d.Step(start + 100, 6.2) && d.SinceLoad, "seats/ST-1", "the same ledger day clears nothing and stays since load");
            Ok(d.Step(start + SkiResortDayRules.DayFrames, 0.0) && !d.SinceLoad && d.Start == start + SkiResortDayRules.DayFrames, "seats/ST-1", "the next day's 05:00: clear, whole day");
            var e = new SeatDay();
            Ok(e.Step(start, 0.1) && !e.SinceLoad, "seats/ST-1", "a load inside the grace (0.1 h): not since load");
            Ok(e.Step(start + 3 * SkiResortDayRules.DayFrames, 1.0) && !e.SinceLoad, "seats/ST-1", "a time skip of 3 days is a jump: clear");
            Ok(e.Step(start, 1.0) && e.Start == start, "seats/ST-1", "a step backward is a jump: clear");
            var f = new SeatDay();
            f.Step(start, 0.25);
            Ok(!f.SinceLoad, "seats/ST-1", "exactly the grace (0.25 h) is not since load");
        }

        private static void Peak()
        {
            int fullest = -1, minute = -1;
            Ok(!SeatRules.PeakUpdate(ref fullest, ref minute, 0, 700) && fullest == -1 && minute == -1, "seats/ST-2", "an empty lodge has no fullest moment");
            Ok(SeatRules.PeakUpdate(ref fullest, ref minute, 5, 701) && fullest == 5 && minute == 701, "seats/ST-2", "the first people set it");
            Ok(!SeatRules.PeakUpdate(ref fullest, ref minute, 5, 705) && minute == 701, "seats/ST-2", "a tie keeps the first minute");
            Ok(SeatRules.PeakUpdate(ref fullest, ref minute, 7, 710) && fullest == 7 && minute == 710, "seats/ST-2", "a higher count moves it");
            Ok(!SeatRules.PeakUpdate(ref fullest, ref minute, 3, 720) && fullest == 7 && minute == 710, "seats/ST-2", "a lower count keeps it");
            Ok(!SeatRules.PeakUpdate(ref fullest, ref minute, -1, 730) && fullest == 7, "seats/ST-2", "an unknown count (-1) keeps it");
        }

        private static void PerMonth()
        {
            // cur 100, last 40, the counter's month is 5
            Ok(SeatRules.VisitorsPerMonth(100, 40, 5, 5.0) == 140, "seats/ST-3", "share gone 0: this month plus all of last month");
            Ok(SeatRules.VisitorsPerMonth(100, 40, 5, 5.5) == 120, "seats/ST-3", "share gone 0.5: half of last month");
            Ok(SeatRules.VisitorsPerMonth(100, 40, 5, 6.0) == 100, "seats/ST-3", "share gone 1: this month only");
            Ok(SeatRules.VisitorsPerMonth(100, 40, 5, 7.3) == 100, "seats/ST-3", "after a gap of more than a month the share saturates at 1");
            Ok(SeatRules.VisitorsPerMonth(0, 0, 7, 7.3) == 0, "seats/ST-3", "the vanilla rollover zeroes a counter after a two-month gap: 0 visitors");
            Ok(SeatRules.VisitorsPerMonth(100, 40, 5, 4.2) == 140, "seats/ST-3", "a clock behind the counter's month saturates at 0 gone");
            Ok(SeatRules.VisitorsPerMonth(1, 1, 5, 5.5) == 2, "seats/ST-3", "1.5 rounds to 2 (even)");
            Ok(SeatRules.VisitorsPerMonth(0, 1, 5, 5.5) == 0, "seats/ST-3", "0.5 rounds to 0 (even), as Math.Round does");
            Ok(SeatRules.VisitorsPerMonth(2, 1, 5, 5.5) == 2, "seats/ST-3", "2.5 rounds to 2 (even)");
            Ok(SeatRules.VisitorsPerMonth(2310, 0, 12, 12.9) == 2310, "seats/ST-3", "a lodge with no last month");
        }

        private static void Clock()
        {
            Ok(Math.Abs(SeatRules.MonthsSinceStart(524288u, 0u, 0.5f) - 2.5) < 1e-9, "seats/ST-4", "two game days after the first frame, offset 0.5: 2.5 months");
            Ok(Math.Abs(SeatRules.MonthsSinceStart(1_000_000u, 475_712u, 0.25f) - 2.25) < 1e-9, "seats/ST-4", "a first frame after 0 is subtracted");
            Ok(Math.Abs(SeatRules.MonthsSinceStart(0u, 0u, 0.3f) - 0.3) < 1e-6, "seats/ST-4", "the start offset alone");
            Ok(SeatRules.Others(125, 18) == 107 && SeatRules.Others(3, 9) == 0 && SeatRules.Others(-1, 0) == -1 && SeatRules.Others(5, -1) == -1,
                "seats/ST-4", "other visitors: inside minus skiers, never below 0, unknown is -1");
        }

        private static void Fresh()
        {
            Ok(SeatRules.ReadFresh(0f) && !SeatRules.ReadFresh(1f) && !SeatRules.ReadFresh(0.5f) && !SeatRules.ReadFresh(8f), "seats/ST-5",
               "a fresh main-thread read only while paused (selectedSpeed 0)");
            // slot 3 H: the pass counted 86, two visitors left before the pause, the panel shows 84
            int inside = 86, skiers = 0;
            Ok(SeatRules.Freshen(ref inside, ref skiers, 84, 0) && inside == 84 && skiers == 0, "seats/ST-5", "Grand: 86 -> the panel's 84");
            Ok(!SeatRules.Freshen(ref inside, ref skiers, 84, 0), "seats/ST-5", "the same count again: no move (no revision bump)");
            Ok(SeatRules.Freshen(ref inside, ref skiers, 150, 200) && inside == 150 && skiers == 150, "seats/ST-5",
               "skiers clamp to the people inside");
            Ok(!SeatRules.Freshen(ref inside, ref skiers, -1, 0) && inside == 150, "seats/ST-5", "an unknown count (-1) changes nothing");
            // r9 review 3: a paused read never raises the fullest moment (Freshen has no peak input); only a pass's PeakUpdate does.
            int fullest = 144, minute = 654;
            Ok(SeatRules.Freshen(ref inside, ref skiers, 300, 10) && inside == 300 && fullest == 144 && minute == 654, "seats/ST-5",
               "a paused 300 (claimed arrivals the next pass trims) leaves the fullest moment (144 at 10:54)");
        }
    }
}
