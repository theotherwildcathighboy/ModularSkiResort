// Tests for the day ledger's pure rules (SkiResortDayRules.cs, 1.1 T342 = H-A of docs/research/1.1/DESIGN-HUB-LIFE.md). Where-tags `dayledger/RD-n`.
//   RD-1  the day: 05:00 is hour 0 of the ledger day, DayStartFrame finds the last 05:00, 04:59 is still yesterday, 05:01 rolls (Next)
//   RD-2  jumps: a time skip of two days or more, or a step backward, is a Jump (yesterday unknown); a day and a bit is Next
//   RD-3  mid-day load: a load later than the grace is "since load"; the first roll keeps that mark in Yesterday, the next day is whole
//   RD-4  the observed wait: from the later of ReadyAt and the lifts' opening; 0 for a future or stale stamp; seconds at 1x
//   RD-5  the groom window: since yesterday's midday (nights split at 12:00); the stamp test (0 never, the uint wrap); a trail is groomed at half its segments
//   RD-6  counting: a skier counts once a day per area, by level, board, origin and "a trail at its level"; the next day counts it again
//   RD-7  the skier cap: past SkierSetCap the count stops and Capped says so; a roll clears it
//   RD-8  the event ring: newest first, EventsMax kept, the rest counted; a roll clears it
//   RD-9  the debounce: the first look sets the state, a flicker shorter than the hold is nothing, a held flip counts once and dates back
//   RD-10 the event tests: NoPower in lift hours after an hour's run (a loaded lift ran), the lift hours, LocalUp, powder, DangerStep
//   RD-11 the missing line: the level with the largest share of skiers without a trail of their level (min skiers, min share, ties low)
//   RD-12 rides: per lift, the busiest (ties: lower key), the longest wait and its minute, the last boarding; the vertical ignores junk; who has the most vertical
//   RD-13 time helpers: HourOf, MinuteOf, MinuteAt across midnight, HoursIntoDay of NaN; the entity key round trip; HasLevelTrail
//   RD-14 lunches (T351b): the area's tally, the lodge's most at once and its first minute, the busiest lodge (ties: lower key), a roll keeps the total in Yesterday
//   RD-15 a skier counted at boarding gets its no-level mark at the top once; a calendar jump inside one frame day is a new day
//   RD-H  T349: the hooks' own work (the area tally: NoteSkier, NoteRides, NoteVertical, NoteLessons) per call, far under the 0.05 ms hook
//         target. Slot 2's 0.53 ms hook max was a log line inside the hook (SkiResortDaySystem.Notes.cs); this times what is left.
//   RD-K  the copied constants equal SkiDayRules' (TicksPerDay, ClaimStartHour, LiftsOpenHour, CloseHour, NightCloseHour, PowderMarkAt)
// Oracles are literal hand values.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.SkiResortDayRules;
using static ResortBatch.Tolerance;

namespace ResortBatch
{
    public static class ResortDayTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Day();
            Jumps();
            MidDayLoad();
            Wait();
            Groom();
            Counting();
            Cap();
            Ring();
            Debounce();
            EventTests();
            Missing();
            Rides();
            Lunches();
            R146();
            Helpers();
            HookCost();
            Constants();
        }

        private static void C(bool ok, string where, string msg) => s_Check(ok, where, msg);
        private static float Tod(double hour) => (float)(hour / 24.0);
        private static long H(double hours) => R.HoldFrames(hours);

        // RD-1
        private static void Day()
        {
            const string W = "dayledger/RD-1 day";
            C(Near(R.HoursIntoDay(Tod(5.0)), 0.0, 1e-4), W, "05:00 is hour 0");
            C(Near(R.HoursIntoDay(Tod(4.5)), 23.5, 1e-4), W, "04:30 is hour 23.5 of the day that began yesterday");
            C(Near(R.HoursIntoDay(Tod(13.0)), 8.0, 1e-4), W, "13:00 is hour 8");
            const uint s0 = 1000000u;   // a 05:00
            C(R.DayStartFrame(s0, Tod(5.0)) == s0, W, "at 05:00 the day starts now");
            C(Math.Abs(R.DayStartFrame(s0 + (uint)H(7.0), Tod(12.0)) - s0) <= 1, W, "12:00 the same day: the start is the 05:00 frame (+-1)");
            uint f0459 = s0 + (uint)(R.DayFrames - H(1.0 / 60.0));
            long st0459 = R.DayStartFrame(f0459, Tod(4.0 + 59.0 / 60.0));
            C(R.RollOf(s0, st0459) == SkiDayRoll.Same, W, "04:59 next morning is still the same ledger day");
            uint f0501 = s0 + (uint)(R.DayFrames + H(1.0 / 60.0));
            long st0501 = R.DayStartFrame(f0501, Tod(5.0 + 1.0 / 60.0));
            C(R.RollOf(s0, st0501) == SkiDayRoll.Next && Math.Abs(st0501 - (s0 + R.DayFrames)) <= 1, W,
              "05:01 next morning rolls to the next day, which starts one day of frames later");
            C(R.RollOf(s0, s0 + R.DayFrames / 2 - 1) == SkiDayRoll.Same, W, "less than half a day apart = the same day");
        }

        // RD-2
        private static void Jumps()
        {
            const string W = "dayledger/RD-2 jumps";
            const long s0 = 5000000;
            C(R.RollOf(s0, s0 + R.DayFrames) == SkiDayRoll.Next, W, "one day later = Next");
            C(R.RollOf(s0, s0 + (long)(R.DayFrames * 1.4)) == SkiDayRoll.Next, W, "a day and 0.4 later = Next");
            C(R.RollOf(s0, s0 + 2L * R.DayFrames) == SkiDayRoll.Jump, W, "two days later = Jump (a day was skipped)");
            C(R.RollOf(s0, s0 - R.DayFrames) == SkiDayRoll.Jump, W, "a step backward = Jump");
            var a = new SkiDayArea();
            a.Clear(false);
            a.NoteSkier(R.Key(5, 1), 1, false, false, true);
            a.Roll(SkiDayRoll.Jump, false);
            C(!a.Yesterday.Known && a.Skiers == 0, W, "a Jump leaves yesterday unknown and today empty");
        }

        // RD-3
        private static void MidDayLoad()
        {
            const string W = "dayledger/RD-3 mid-day load";
            C(!R.SinceLoad(R.HoursIntoDay(Tod(5.0))), W, "a load at 05:00 misses nothing");
            C(!R.SinceLoad(R.HoursIntoDay(Tod(5.1))), W, "a load at 05:06 is inside the 15-minute grace");
            C(R.SinceLoad(R.HoursIntoDay(Tod(5.5))), W, "a load at 05:30 is since load");
            C(R.SinceLoad(R.HoursIntoDay(Tod(13.0))), W, "a load at 13:00 is since load");
            C(R.SinceLoad(R.HoursIntoDay(Tod(3.0))), W, "a load at 03:00 (hour 22 of the day) is since load");
            var a = new SkiDayArea();
            a.Clear(R.SinceLoad(R.HoursIntoDay(Tod(13.0))));
            a.NoteSkier(R.Key(1, 1), 0, false, false, true);
            a.NoteRides(R.Key(100, 1), 3, 0, 800);
            C(a.SinceLoad && a.Skiers == 1 && !a.Yesterday.Known, W, "the loaded day counts since load; yesterday unknown");
            a.Roll(SkiDayRoll.Next, false);
            C(a.Yesterday.Known && a.Yesterday.SinceLoad && a.Yesterday.Skiers == 1 && a.Yesterday.Rides == 3, W,
              "the first roll keeps the partial day as Yesterday, marked since load");
            C(!a.SinceLoad && a.Skiers == 0 && a.Rides == 0 && a.LastBoardMinute == -1, W, "the next day is whole and empty");
            a.Roll(SkiDayRoll.Next, false);
            C(a.Yesterday.Known && !a.Yesterday.SinceLoad && a.Yesterday.Skiers == 0, W, "the second roll: a whole (empty) yesterday");
        }

        // RD-4
        private static void Wait()
        {
            const string W = "dayledger/RD-4 line";
            C(R.RollHour == 5.0, W, "the ledger day rolls at 05:00");
            // the day's longest line is the most people in one lift's line at a boarding
            var a = new SkiDayArea();
            a.Clear(false);
            long l1 = R.Key(7, 1), l2 = R.Key(8, 1);
            a.NoteRides(l1, 2, 40, 600);
            a.NoteRides(l2, 2, 75, 610);
            a.NoteRides(l1, 2, 12, 620);
            C(a.LongestLine(out long lift, out int line, out int minute) && lift == l2 && line == 75 && minute == 610, W, "the longest line, its lift and its minute");
            a.NoteRides(l1, 2, 75, 630);
            C(a.LongestLine(out lift, out line, out minute) && lift == (l1 < l2 ? l1 : l2) && line == 75, W, "a tie goes to the lower key");
            var empty = new SkiDayArea();
            empty.Clear(false);
            empty.NoteRides(l1, 3, 0, 600);
            C(!empty.LongestLine(out _, out _, out int none) && none == -1, W, "boardings with nobody left in line name no line");
        }

        // RD-5
        private static void Groom()
        {
            const string W = "dayledger/RD-5 groom";
            const long day = 3000000;
            long since = R.GroomWindowStart(day);
            C(since == day - H(17.0), W, "the window opens at yesterday's midday (17 h before the 05:00 roll)");
            C(!R.GroomedSince(0, since), W, "stamp 0 = never groomed");
            C(R.GroomedSince((int)(since + 1), since) && R.GroomedSince((int)since, since), W, "groomed at or after the window start");
            C(!R.GroomedSince((int)(since - 1), since), W, "groomed before the window = not last night");
            C(R.GroomedSince(unchecked((int)3000000000u), 2999999000L), W, "a frame past int.MaxValue reads back through uint");
            C(R.GroomedSince(5, 0), W, "a window start at or before 0 counts any stamp");
            C(R.TrailGroomed(1, 2) && R.TrailGroomed(3, 3) && !R.TrailGroomed(1, 3) && !R.TrailGroomed(0, 0), W,
              "a trail is groomed when half or more of its segments are; no segments = not groomable");
            // last night [yesterday 12:00, today 12:00), tonight from today's midday (a dusk stamp before the close is tonight's)
            long tonight = R.GroomTonightStart(day);
            C(tonight == day + H(7.0), W, "tonight's shift opens at today's midday (7 h after the 05:00 roll)");
            C(R.GroomedBetween((int)(tonight - 1), since, tonight) && !R.GroomedBetween((int)tonight, since, tonight), W,
              "a stamp after today's midday is not last night's");
            C(R.GroomedBetween((int)(tonight + 5), tonight, 0) && !R.GroomedBetween((int)(tonight - 5), tonight, 0), W,
              "tonight counts from midday, no upper end");
            long dusk = day + H(16.0 - 5.0), dawn = day + H(6.0 - 5.0);
            C(R.GroomedBetween((int)dusk, tonight, 0), W, "D13: a dusk stamp at 16:00 (dark before the 16:30 close) counts tonight");
            C(R.GroomedBetween((int)dawn, since, tonight) && !R.GroomedBetween((int)dawn, tonight, 0), W,
              "a pre-dawn stamp at 06:00 counts last night, never tonight");
            C(!R.GroomTonight(10.0, false, 50), W, "15:00 with rides: last night");
            C(R.GroomTonight(11.5, false, 50), W, "16:30 with rides: tonight");
            C(!R.GroomTonight(16.0, true, 50) && R.GroomTonight(17.0, true, 50), W, "a night run: tonight from 22:00");
            C(!R.GroomTonight(16.0, false, 0), W, "a day without rides keeps last night (the first open day after the close)");
            const string D = "dayledger/danger event";
            C(R.DangerEvent(1, 2, true) && R.DangerEvent(3, 1, true), D, "a move up or down in lift hours is an event");
            C(!R.DangerEvent(2, 2, true) && !R.DangerEvent(-1, 2, true) && !R.DangerEvent(2, -1, true), D, "no move, or a level not known: none");
            C(!R.DangerEvent(1, 3, false), D, "outside lift hours: none (read at the next pass in lift hours)");
            // the danger watch runs each pass with its own hold; the event is dated to when the row first showed the new word
            int seen = -1, pend = -1;
            long dSince = 0, dh = H(R.DangerHoldHours);
            C(!R.DangerStep(ref seen, ref pend, ref dSince, 2, true, 100) && seen == 2 && pend == -1, D, "the first read sets the level, no event");
            C(!R.DangerStep(ref seen, ref pend, ref dSince, -1, true, 200) && seen == 2, D, "a level not known changes nothing");
            C(!R.DangerStep(ref seen, ref pend, ref dSince, 3, true, 1000) && pend == 3 && dSince == 1000, D, "a move starts pending");
            C(!R.DangerStep(ref seen, ref pend, ref dSince, 2, true, 1500) && pend == -1 && seen == 2, D, "back before the hold: nothing");
            C(!R.DangerStep(ref seen, ref pend, ref dSince, 3, true, 2000) && !R.DangerStep(ref seen, ref pend, ref dSince, 3, true, 2000 + dh - 1), D,
              "held one frame short: nothing");
            C(R.DangerStep(ref seen, ref pend, ref dSince, 3, true, 2000 + dh) && seen == 3 && dSince == 2000 && pend == -1, D,
              "held the full hold: one event, dated to the frame the new word first showed");
            C(!R.DangerStep(ref seen, ref pend, ref dSince, 3, true, 2000 + 3 * dh), D, "the same level again: no second event");
            C(!R.DangerStep(ref seen, ref pend, ref dSince, 1, false, 90000) && seen == 3 && pend == -1, D, "a night move waits (lift hours only)");
            C(dh == 2731, D, "the danger hold: a quarter hour = 2,731 frames");
        }

        // RD-15
        private static void R146()
        {
            const string W = "dayledger/RD-15 r146";
            var a = new SkiDayArea();
            a.Clear(false);
            long k = R.Key(40, 1);
            C(a.NoteSkier(k, 1, false, true, true) && a.Skiers == 1 && a.Levels[1] == 1 && a.NoLevel[1] == 0, W,
              "D5: a skier counts at its first boarding (level known, a trail at its level assumed)");
            C(!a.NoteSkier(k, 1, false, true, false) && a.Skiers == 1 && a.NoLevel[1] == 1, W,
              "its first top without a trail of its level adds the no-level mark, never a second skier");
            C(!a.NoteSkier(k, 1, false, true, false) && a.NoLevel[1] == 1, W, "the mark counts once a day");
            long k2 = R.Key(41, 1);
            C(a.NoteSkier(k2, 2, false, false, false) && a.NoLevel[2] == 1 && !a.NoteSkier(k2, 2, false, false, false) && a.NoLevel[2] == 1, W,
              "a skier first seen at a top without its level counts once, marked once");
            a.Roll(SkiDayRoll.Next, false);
            C(a.NoLevel[1] == 0 && a.NoteSkier(k, 1, false, true, false) && a.NoLevel[1] == 1, W, "a roll clears the marks with the skiers");
            const string J = "dayledger/RD-15 date jump";
            C(!R.DateJumped(2027.50, 2027.50 + 1.0 / 12.0, 12) && !R.DateJumped(2027.50, 2027.55, 12), J, "one game day (a month at 12 days a year) is no jump");
            C(R.DateJumped(2027.50, 2027.75, 12) && R.DateJumped(2027.75, 2027.50, 12), J, "D6: July to October inside one frame day is a jump (either way)");
            C(R.DateJumped(2027.95, 2028.20, 12) && !R.DateJumped(2027.98, 2028.02, 12), J, "across a year: the years add up");
            C(!R.DateJumped(2027.50, 2027.75, 4) && R.DateJumped(2027.50, 2027.90, 4), J, "4 days a year (a time mod): one day is a quarter year, no jump; 1.6 days is");
            C(!R.DateJumped(2027.50, 2027.50 + 1.0 / 365.0, 365) && R.DateJumped(2027.50, 2027.51, 365), J, "365 days a year: a day is no jump, 3.65 days is");
            C(!R.DateJumped(double.NaN, 2027.5, 12) && !R.DateJumped(2027.5, double.PositiveInfinity, 12) && !R.DateJumped(2027.5, 2028.5, 0), J,
              "unknown or no days per year: never a jump");
        }

        // RD-6
        private static void Counting()
        {
            const string W = "dayledger/RD-6 counting";
            var a = new SkiDayArea();
            a.Clear(false);
            long k1 = R.Key(10, 1), k2 = R.Key(11, 1), k3 = R.Key(12, 3), k4 = R.Key(13, 1);
            C(a.NoteSkier(k1, 0, false, false, true), W, "a new skier counts");
            C(!a.NoteSkier(k1, 0, false, false, true), W, "the same skier again today does not");
            a.NoteSkier(k2, 1, true, true, false);
            a.NoteSkier(k3, 2, false, false, false);
            a.NoteSkier(k4, 7, true, false, true);
            C(a.Skiers == 4 && a.Boarders == 2 && a.Tourists == 1 && a.Residents == 3, W, "4 skiers, 2 boarders, 1 tourist, 3 residents");
            C(a.Levels[0] == 1 && a.Levels[1] == 1 && a.Levels[2] == 1 && a.Levels[3] == 1, W, "one per level; level 7 clamps to the top level");
            C(a.NoLevel[1] == 1 && a.NoLevel[2] == 1 && a.NoLevel[0] == 0 && a.NoLevel[3] == 0, W, "no trail at their level: the blue and the black");
            a.NoteLessons(2);
            a.NoteLessons(-1);
            a.NoteLevelsGained(1);
            a.NoteLevelsGained(0);
            C(a.Lessons == 2 && a.LevelsGained == 1, W, "lessons and levels add, zero and negative are ignored");
            a.Roll(SkiDayRoll.Next, false);
            C(a.Yesterday.Skiers == 4 && a.Yesterday.Lessons == 2 && a.Yesterday.LevelsGained == 1, W, "the roll keeps the totals");
            C(a.NoteSkier(k1, 0, false, false, true) && a.Skiers == 1, W, "the next day counts the same skier again");
        }

        // RD-7
        private static void Cap()
        {
            const string W = "dayledger/RD-7 cap";
            var a = new SkiDayArea();
            a.Clear(false);
            for (int i = 1; i <= R.SkierSetCap + 5; i++)
                a.NoteSkier(R.Key(i, 1), 1, false, false, true);
            C(R.SkierSetCap == 50000 && a.Skiers == R.SkierSetCap && a.Seen.Count == R.SkierSetCap, W, "the set stops at 50,000");
            C(a.Capped, W, "Capped says the count is a lower bound");
            C(!a.NoteSkier(R.Key(1, 1), 1, false, false, true), W, "a known skier is still not counted twice at the cap");
            a.Roll(SkiDayRoll.Next, false);
            C(!a.Capped && a.Seen.Count == 0 && a.Yesterday.Skiers == R.SkierSetCap, W, "the roll clears the set and the mark");
        }

        // RD-8
        private static void Ring()
        {
            const string W = "dayledger/RD-8 ring";
            var a = new SkiDayArea();
            a.Clear(false);
            for (int i = 1; i <= R.EventsMax + 2; i++)
                a.AddEvent(SkiDayEventKind.NoPower, 600 + i, R.Key(i, 1));
            C(R.EventsMax == 12 && a.Events.Count == 12 && a.MoreEvents == 2, W, "14 events: 12 kept, 2 counted");
            C(a.Events[0].Minute == 614 && a.Events[1].Minute == 613 && a.Events[11].Minute == 603, W, "newest first");
            C(a.Events[0].Subject == R.Key(14, 1) && a.Events[0].Kind == SkiDayEventKind.NoPower, W, "kind and subject kept");
            a.StoppedToday.Add(R.Key(1, 1));
            a.PowderToday = true;
            a.Groomed = 4;
            a.NewSnowCm = 12;
            a.Roll(SkiDayRoll.Next, false);
            C(a.Events.Count == 0 && a.MoreEvents == 0 && a.StoppedToday.Count == 0 && !a.PowderToday, W, "the roll clears the ring and the per-day memory");
            C(a.Groomed == 4 && a.NewSnowCm == 12, W, "snapshots (groomed, new snow) survive the roll until the next hourly pass");
            C((byte)SkiDayEventKind.NoPower == 1 && (byte)SkiDayEventKind.Powder == 5 && (byte)SkiDayEventKind.LocalUp == 9, W,
              "the kind numbers are the contract's (never renumber)");
            C((byte)SkiDayEventKind.DangerChange == 21 && (byte)SkiDayEventKind.RidersReleased == 22 && (byte)SkiDayEventKind.PatrolSweepStart == 23, W,
              "RidersReleased 22 and PatrolSweepStart 23 append after DangerChange 21");
        }

        // RD-9
        private static void Debounce()
        {
            const string W = "dayledger/RD-9 debounce";
            long hold = H(R.PowerHoldHours);
            C(hold == 546, W, "three minutes = 546 frames, over the lift's own 512-frame flicker guard (LiftServedRule.PowerBackHoldFrames)");
            var d = default(SkiDebounced);
            C(!R.Step(ref d, true, 1000, hold) && d.Known && d.State && d.StateSince == 1000, W, "the first look sets the state, no flip");
            C(!R.Step(ref d, false, 2000, hold) && d.Pending && d.State, W, "a flip starts pending");
            C(!R.Step(ref d, true, 3000, hold) && !d.Pending, W, "back before the hold: a flicker, nothing");
            C(!R.Step(ref d, false, 4000, hold) && !R.Step(ref d, false, 4000 + hold - 1, hold), W, "held one frame short: still nothing");
            C(R.Step(ref d, false, 4000 + hold, hold) && !d.State && d.StateSince == 4000, W, "held the full hold: one flip, dated to when it began");
            C(!R.Step(ref d, false, 4000 + 2 * hold, hold), W, "the same state again: no second flip");
        }

        // RD-10
        private static void EventTests()
        {
            const string W = "dayledger/RD-10 event tests";
            C(R.NoPowerEvent(true, H(1.0)) && !R.NoPowerEvent(true, H(1.0) - 1) && !R.NoPowerEvent(false, H(5.0)), W,
              "NoPower: in lift hours, after at least an hour's run");
            // a lift of the loaded save counts as having run (a cut 4 minutes after a load is the day's event); a new lift runs from now
            C(R.FirstSeenSince(100000, true) == 100000 - H(R.PowerRanHours) && R.FirstSeenSince(100000, false) == 100000, W,
              "a lift seen at the load ran PowerRanHours before it; one built later from its first look");
            long load = 500000, cut = load + H(4.0 / 60.0);
            C(R.NoPowerEvent(true, cut - R.FirstSeenSince(load, true)) && !R.NoPowerEvent(true, cut - R.FirstSeenSince(load, false)), W,
              "a power cut 4 minutes after the load is an event for a lift of the save, not for one just built");
            C(!R.InLiftHours(8.99, false) && R.InLiftHours(9.0, false) && R.InLiftHours(16.49, false) && !R.InLiftHours(16.5, false), W,
              "the lift hours are 09:00 to 16:30");
            C(R.InLiftHours(21.0, true) && !R.InLiftHours(22.0, true), W, "an open night run keeps them until 22:00");
            C(R.StormEvent(true, false, true, false) && !R.StormEvent(false, false, true, false) && !R.StormEvent(false, true, true, false), W,
              "r230: a storm hold (\"closed: storm\") only in lift hours, never at 01:00");
            C(R.StormEvent(true, true, false, false) && !R.StormEvent(true, false, false, false) && !R.StormEvent(false, true, false, false), W,
              "r230: \"open again\" only in lift hours and only after a closed was recorded that day");
            C(!R.StormEvent(true, false, true, true) && R.StormEvent(true, true, false, true), W,
              "r326: no \"closed: storm\" for a lift that waits for snow anyway; a storm that began before the area closed still ends");
            C(R.TrailHazardEvent(true, true, false) && !R.TrailHazardEvent(false, true, false) && R.TrailHazardEvent(true, false, true)
              && !R.TrailHazardEvent(true, false, false) && !R.TrailHazardEvent(false, false, true), W,
              "r230: a danger closure / reopening of a trail only in lift hours, a reopening only after its closure today");
            C(R.ThinEvent(true, true) && !R.ThinEvent(true, false) && !R.ThinEvent(false, true), W,
              "r144: \"closed: thin snow\" only in lift hours of the open season (no July line for a summit cat track)");
            C(!R.InLiftHours(7.0, false), W, "r144: the patrol's morning check (07:00, TrailSnowRules.MorningCheckHour) is before the lift hours: a cat track closed there is no event");
            C(R.LocalUpEvent(true, 1, 2) && R.LocalUpEvent(true, 0, 3) && !R.LocalUpEvent(false, 1, 2) && !R.LocalUpEvent(true, 2, 3)
              && !R.LocalUpEvent(true, 0, 1), W, "LocalUp: a local crossing into Advanced, once");
            C(R.PowderDay(0.5) && !R.PowderDay(0.49) && !R.PowderDay(double.NaN), W, "powder at 0.5 and over; NaN is unknown, no powder");
        }

        // RD-11
        private static void Missing()
        {
            const string W = "dayledger/RD-11 missing line";
            C(R.MissingLevel(new[] { 20, 10, 9, 0 }, new[] { 5, 6, 9, 0 }) == 1, W,
              "blue 6 of 10 without a blue trail; black 9 of 9 is under the 10-skier minimum");
            C(R.MissingLevel(new[] { 20, 10, 0, 0 }, new[] { 9, 4, 0, 0 }) == -1, W, "under half: no missing line");
            C(R.MissingLevel(new[] { 10, 10, 0, 0 }, new[] { 6, 6, 0, 0 }) == 0, W, "a tie goes to the lower level");
            C(R.MissingLevel(new[] { 10, 10, 0, 0 }, new[] { 6, 9, 0, 0 }) == 1, W, "the larger share wins");
            C(R.MissingLevel(null, null) == -1 && R.MissingLevel(new int[4], new int[4]) == -1, W, "nothing = -1");
        }

        // RD-12
        private static void Rides()
        {
            const string W = "dayledger/RD-12 rides";
            var a = new SkiDayArea();
            a.Clear(false);
            long l1 = R.Key(200, 1), l2 = R.Key(100, 1);
            C(!a.Busiest(out _, out _) && !a.LongestLine(out _, out _, out int none) && none == -1, W, "nobody rode: no busiest, no line");
            a.NoteRides(l1, 4, 120, 540);
            a.NoteRides(l2, 4, 0, 545);
            a.NoteRides(l1, 0, 99999, 550);
            C(a.Rides == 8 && a.LastBoardMinute == 545, W, "8 rides, the last boarding at 545; a 0-count call is nothing");
            C(a.Busiest(out long busy, out int busyRides) && busy == l2 && busyRides == 4, W, "a tie on rides goes to the lower key");
            a.NoteRodeOn(l1, 3);
            a.NoteRodeOn(R.Key(300, 1), 0);
            C(a.Busiest(out busy, out busyRides) && busy == l1 && busyRides == 7 && a.Rides == 8 && a.Lifts.Count == 2, W, "3 riders from the lift below: busiest, and no ride more");
            C(a.LongestLine(out long wl, out int wf, out int wm) && wl == l1 && wf == 120 && wm == 540, W, "the longest line (people) and its minute");
            a.NoteRides(l2, 1, 120, 600);
            C(a.LongestLine(out wl, out wf, out wm) && wl == l2 && wf == 120 && wm == 600, W, "a tie on the line goes to the lower key");
            a.NoteRides(l1, 1, 90, 610);
            C(a.LongestLine(out wl, out wf, out wm) && wl == l2 && wf == 120, W, "a shorter line later never lowers the day's longest");
            a.NoteRides(l1, 1, -5, 615);
            C(a.LongestLine(out wl, out wf, out wm) && wf == 120, W, "a negative line is ignored");
            long s1 = R.Key(40, 1), s2 = R.Key(41, 3);
            a.NoteMostVertical(s1, 0f);
            a.NoteMostVertical(s1, float.NaN);
            C(a.MostVerticalBy == 0 && a.MostVerticalM == 0f, W, "no height: no skier with the most vertical");
            a.NoteMostVertical(s1, 900f);
            a.NoteMostVertical(s2, 900f);
            C(a.MostVerticalBy == s1 && a.MostVerticalM == 900f, W, "the same height: the first skier keeps it");
            a.NoteMostVertical(s2, 1300f);
            a.NoteMostVertical(s1, 1200f);
            C(a.MostVerticalBy == s2 && a.MostVerticalM == 1300f, W, "the higher one takes it, a lower one does not");
            a.NoteMostVertical(s2, 1700f);
            C(a.MostVerticalBy == s2 && a.MostVerticalM == 1700f && R.IndexOfKey(a.MostVerticalBy) == 41 && R.VersionOfKey(a.MostVerticalBy) == 3, W, "the same skier rides on");
            a.NoteVertical(350.0);
            a.NoteVertical(-20.0);
            a.NoteVertical(double.NaN);
            a.NoteVertical(double.PositiveInfinity);
            C(Near(a.VerticalM, 350.0, 1e-9), W, "the vertical adds drops; negative, NaN and infinity are ignored");
            // The vertical per lift ride, riders x rise (358 rides of a 300 m lift: 107,400 m); a falling, NaN or infinite rise and
            // zero or negative riders add nothing
            var v = new SkiDayArea();
            v.Clear(false);
            v.NoteRideVertical(358, 300.0);
            v.NoteRideVertical(4, -12.0);
            v.NoteRideVertical(0, 300.0);
            v.NoteRideVertical(-2, 300.0);
            v.NoteRideVertical(3, double.NaN);
            v.NoteRideVertical(3, double.PositiveInfinity);
            C(Near(v.VerticalM, 107400.0, 1e-6), W, "NoteRideVertical: riders x rise; bad inputs add nothing");
        }

        // RD-14
        private static void Lunches()
        {
            const string W = "dayledger/RD-14 lunches";
            var a = new SkiDayArea();
            a.Clear(false);
            long l1 = R.Key(200, 1), l2 = R.Key(100, 1);
            C(!a.BusiestLodge(out _, out SkiDayLodge none) && none.Lunches == 0 && a.Lunches == 0, W, "no lunch: no busiest lodge");
            a.NoteLunch(l1, 1, 700);
            a.NoteLunch(l1, 2, 705);
            a.NoteLunch(l1, 3, 710);
            a.NoteLunch(l1, 2, 720);   // two left, one came: not a new peak
            a.NoteLunch(l2, 1, 730);
            a.NoteLunch(0L, 5, 740);   // Entity.Null: nothing
            C(a.Lunches == 5, W, "five lunches counted; the null lodge counts nothing");
            C(a.BusiestLodge(out long busy, out SkiDayLodge d) && busy == l1 && d.Lunches == 4 && d.Peak == 3 && d.PeakMinute == 710, W,
              "the busiest lodge has 4 lunches, a peak of 3 at once, first reached at 710 (not the later 2)");
            a.NoteLunch(l2, 1, 750);
            a.NoteLunch(l2, 4, 760);
            a.NoteLunch(l2, 2, 770);   // a tie on lunches: 4 and 4
            C(a.BusiestLodge(out busy, out d) && busy == l2 && d.Lunches == 4 && d.Peak == 4 && d.PeakMinute == 760, W, "a tie on lunches goes to the lower key");
            a.Roll(SkiDayRoll.Next, false);
            C(a.Lunches == 0 && !a.BusiestLodge(out _, out _) && a.Yesterday.Known && a.Yesterday.Lunches == 8, W, "a roll starts the day at 0 and keeps the 8 lunches in Yesterday");
            a.NoteLunch(l1, 1, 700);
            a.Roll(SkiDayRoll.Jump, false);
            C(!a.Yesterday.Known && a.Yesterday.Lunches == 0, W, "a jump forgets yesterday's lunches");
        }

        // RD-13
        private static void Helpers()
        {
            const string W = "dayledger/RD-13 helpers";
            C(R.MinuteOf(Tod(12.0)) == 720 && R.MinuteOf(0f) == 0 && R.MinuteOf(Tod(23.99)) == 1439, W, "MinuteOf: 12:00 = 720, the day's last minute 1439");
            C(Near(R.HourOf(Tod(16.5)), 16.5, 1e-4), W, "HourOf 16:30");
            C(R.MinuteAt(10, 100000, 100000 - H(1.0)) == 1390, W, "an hour before 00:10 is 23:10 (wraps)");
            C(R.MinuteAt(600, 5000, 9000) == 600, W, "a later frame is not in the past (no step back)");
            C(R.HoursIntoDay(float.NaN) == 0.0 && R.HourOf(float.NaN) == 0.0, W, "NaN reads as 0");
            long k = R.Key(123456, 7);
            C(R.IndexOfKey(k) == 123456 && R.VersionOfKey(k) == 7 && R.Key(0, 0) == 0, W, "the entity key round trip; 0 = Entity.Null");
            var bands = new List<sbyte> { 2, 3 };
            C(R.HasLevelTrail(bands, 1) && R.HasLevelTrail(bands, 2) && !R.HasLevelTrail(bands, 0) && !R.HasLevelTrail(null, 0), W,
              "HasLevelTrail: band = level + 1 (a blue skier needs band 2)");
        }

        // RD-H (T349)
        private static void HookCost()
        {
            const string W = "dayledger/RD-H hook cost";
            var area = new SkiDayArea();
            area.Clear(false);
            const int n = 200000;
            // warm the code (the game's hooks are warmed by SkiWarmUp at the preload)
            for (int i = 0; i < 1000; i++)
            {
                area.NoteSkier(i, i & 3, (i & 4) != 0, (i & 8) != 0, true);
                area.NoteRides(1000 + (i & 7), 1, i & 1023, 600);
            }
            area.Clear(false);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            double worst = 0.0;
            for (int i = 0; i < n; i++)
            {
                long a = System.Diagnostics.Stopwatch.GetTimestamp();
                area.NoteSkier(i % 40000, i & 3, (i & 4) != 0, (i & 8) != 0, (i & 16) != 0);
                area.NoteRides(1000 + (i & 7), 1 + (i & 1), i & 1023, 600 + (i & 63));
                area.NoteVertical(120.0);
                area.NoteLessons(1);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (ms > worst)
                    worst = ms;
            }
            double mean = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / n;
            Console.WriteLine(FormattableString.Invariant($"INFO  RD-H [cost] the area tally of four hooks: mean {mean * 1000.0:F3} us, worst {worst:F3} ms over {n} calls (.NET 8; the Day [cost] hook target is 0.05 ms)"));
            C(mean < 0.005, W, FormattableString.Invariant($"the tally's mean per call is far under the 0.05 ms target ({mean:F5} ms)"));
            C(area.Skiers == 40000 && area.Rides > 0, W, "the tally still counts (40,000 distinct skiers)");
        }

        // RD-K
        private static void Constants()
        {
            const string W = "dayledger/RD-K constants";
            C(R.DayFrames == SkiDayRules.TicksPerDay, W, "DayFrames = SkiDayRules.TicksPerDay");
            C(R.RollHour == SkiDayRules.ClaimStartHour, W, "the roll is SkiDayRules.ClaimStartHour (05:00)");
            C(R.LiftsOpenHour == SkiDayRules.LiftsOpenHour && R.CloseHour == SkiDayRules.CloseHour && R.NightCloseHour == SkiDayRules.NightCloseHour,
              W, "lift hours = SkiDayRules'");
            C(R.PowderMarkAt == SkiDayRules.PowderMarkAt, W, "powder mark = SkiDayRules.PowderMarkAt");
            C(Near(R.FramesPerHour, SkiDayRules.FramesPerHour, 1e-9), W, "frames per hour agree");
            // 1.1 T354c (contract 88): the hub's hazard facts. Enum values never renumber (bindings.ts SKI_DAY_EVENT / LIFT_CLOSED_WHY).
            C((int)SkiDayEventKind.PowderRush == 10 && (int)SkiDayEventKind.BuildingsLost == 15 && (int)SkiDayEventKind.StormStop == 16 &&
              (int)SkiDayEventKind.StormOver == 17 && (int)SkiDayEventKind.MapSlide == 24, W, "ledger kinds 10..17 and 24 keep their numbers");
            C(default(SkiDayEvent).Count == 0, W, "an event with no number reads Count 0");
            C(HubRules.LiftClosedWhyOf(false, false, false, false, false) == LiftClosedWhy.None, W, "a lift that takes riders has no reason");
            C(HubRules.LiftClosedWhyOf(true, true, true, true, true, true) == LiftClosedWhy.Destroyed, W, "a ruin first");
            C(HubRules.LiftClosedWhyOf(true, true, true, false, true, true) == LiftClosedWhy.Debris, W, "then the slide's debris close");
            C(HubRules.LiftClosedWhyOf(true, true, true, false, false, true) == LiftClosedWhy.Storm, W, "then a storm hold");
            C(HubRules.LiftClosedWhyOf(true, true, true, false, false, false) == LiftClosedWhy.Player, W, "then the player's Close");
            C(HubRules.LiftClosedWhyOf(false, true, true, false, false) == LiftClosedWhy.Opening && HubRules.LiftClosedWhyOf(false, true, false, false, false) == LiftClosedWhy.NoTrail,
              W, "a timed control reads Opening, every top trail closed reads NoTrail");
            C(AvalancheRules.MinuteOfFrame(0, 100, 600) == -1 && AvalancheRules.MinuteOfFrame(100 + (int)(R.FramesPerHour * 2.0), 100, 600) == 720 &&
              AvalancheRules.MinuteOfFrame(100 + (int)(R.FramesPerHour * 2.0), 100, 1380) == 60 && AvalancheRules.MinuteOfFrame(500, 100, -1) == -1 && SteadyClock(),
              W, "the clock minute a closure ends: two hours ahead from 10:00 is 12:00, it wraps past midnight, no clock or a past frame is -1");
            var hp = new List<HubProblem>();
            HubProblems.Build(new HubProblemInput { HazardClosedTrails = 2, HazardDebrisTrails = 1, AttractionFull = -1, IfOneLodge = -1, IfLodgesOn = -1 }, hp);
            C(hp.Exists(p => p.Code == HubProblemCode.HazardClosed && p.Count == 2 && p.Severity == 1) &&
              hp.Exists(p => p.Code == HubProblemCode.HazardDebris && p.Count == 1 && p.Severity == 1), W, "the two hazard problem rows");
        }

        /// <summary>Read every 64 frames from 05:00 on, a control that ends at 13:00 names 13:00 each time, never 12:59.</summary>
        private static bool SteadyClock()
        {
            int until = 1000 + (int)Math.Round(8.0 * R.FramesPerHour);
            for (uint f = 1000; f < until - 64; f += 64)
                if (AvalancheRules.MinuteOfFrame(until, f, 300.0 + (f - 1000) * 60.0 / R.FramesPerHour) != 780)
                    return false;
            return true;
        }
    }
}
