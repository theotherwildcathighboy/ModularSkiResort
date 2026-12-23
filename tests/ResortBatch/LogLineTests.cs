// LL-1..LL-9: SkiLogLine (mod/SkiResortMod/Systems/SkiLogLine.cs), the counter-line builders. Compact keeps the head verbatim and drops
// the tail's zero clauses (labels move on, emptied groups go, clock times and quoted names never count); WithoutEntityIds is the compare
// key of the catalog's ARMED line; WaitForNames gates the "Skiers [lifts]" line; NotArmedLine folds the main menu's NOT ARMED lines;
// Changed keeps a paused sim from repeating the "Skiers:" summary (LL-9).

using System;

namespace ResortBatch
{
    public static class LogLineTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            Compact(check);
            Labels(check);
            Guards(check);
            RealLines(check);
            Helpers(check);
            NotArmed(check);
            Repeats(check);
        }

        private static string Compact(string head, string tail) => SkiResortMod.Systems.SkiLogLine.Compact(head, tail);

        private static string Drop(string list) => SkiResortMod.Systems.SkiLogLine.DropZeros(list);

        private static void Expect(Func<bool, string, string, bool> check, string id, string got, string want, string what)
        {
            check(got == want, id, what + ": want [" + want + "], got [" + got + "]");
        }

        private static void Compact(Func<bool, string, string, bool> check)
        {
            Expect(check, "LL-1a", Compact("Skiers: 3 on the runs, 0 walking", ", chained 0, rehosted 2, lost 0"),
                   "Skiers: 3 on the runs, 0 walking, rehosted 2", "the head keeps its zeros, the tail loses its zero clauses");
            Expect(check, "LL-1b", Compact("H: 10 gantries", " (34 blade(s), 0 on back faces), 0 with fewer than two rows; names on"),
                   "H: 10 gantries (34 blade(s)); names on", "a leading group of the head's last item is compacted, text without digits stays");
            Expect(check, "LL-1c", Compact("H", " (0 a, 0 b), 1 c"), "H, 1 c", "an emptied group goes with the space before it");
            Expect(check, "LL-1d", Compact("H", ", 0 a; 0 b"), "H", "an all-zero tail leaves the head alone");
            Expect(check, "LL-1e", Drop("a 1, 0 b; c 2"), "a 1; c 2", "a dropped item hands on the stronger separator");
            Expect(check, "LL-1f", Drop("a 1; 0 b, c 2"), "a 1; c 2", "the stronger separator before a dropped item wins");
            Expect(check, "LL-1g", Drop("0 home (hidden instead: 0 without a route, 3 too long), 0 done"), "0 home (hidden instead: 3 too long)",
                   "a kept item keeps its own zero, its group is compacted with the label moved on");
            Expect(check, "LL-1h", Drop("12 at -3.0 m, 0.000 ms, 0.004 ms, 0 % lead back"), "12 at -3.0 m, 0.004 ms",
                   "decimals: 0.000 is zero, 0.004 is not");
            Expect(check, "LL-1i", Compact("Lifts", ", ended 3: 0 skied off, 3 home"), "Lifts, ended 3: 0 skied off, 3 home",
                   "an item with a digit label keeps its zero head; the list goes on");
        }

        private static void Labels(Func<bool, string, string, bool> check)
        {
            Expect(check, "LL-2a", Drop("boot walks: 0 to a line, 3 arrived; 0 home"), "boot walks: 3 arrived",
                   "a dropped item's label moves to the next kept item of its list");
            Expect(check, "LL-2b", Drop("a 1; stations: 0 moved off, 0 dropped; b 2"), "a 1; b 2", "a label of an all-zero list goes with it");
            Expect(check, "LL-2c", Drop("x: 0 a; 2 b"), "2 b", "a label never crosses a \"; \"");
            Expect(check, "LL-2d", Drop("ways home (walked of all): line 0/0, top 0/0, party 2/5"), "ways home (walked of all): party 2/5",
                   "a label with a group moves on as well");
            Expect(check, "LL-2g", Drop("ways home (walked of all): line 4/9, top 0/0, run's end 0/70"), "ways home (walked of all): line 4/9, run's end 0/70",
                   "none walked of many is news and stays");
            Expect(check, "LL-2e", Drop("lift lines 47: 0 sign(s) moved off, 0 dropped"), "lift lines 47: 0 sign(s) moved off",
                   "a label with a digit is the item's own data: the item stays");
            Expect(check, "LL-2f", Drop("skipped: 0 for no seat, 2 for no lodge"), "skipped: 2 for no lodge", "the label of the next item");
        }

        private static void Guards(Func<bool, string, string, bool> check)
        {
            Expect(check, "LL-3a", Drop("latest deadline 21:00, 0 x, 0 at the first pass after 11:15"), "latest deadline 21:00",
                   "a clock time is no digit: the time item stays (no digits), the zero item with a time goes");
            Expect(check, "LL-3b", Drop("runs \"Run 0, (A\", 0 x"), "runs \"Run 0, (A\"", "a quoted name is opaque (its comma, paren and 0)");
            Expect(check, "LL-3c", Drop("a (0 b, 0 c"), "a (0 b, 0 c", "unbalanced parentheses: the text unchanged");
            Expect(check, "LL-3d", Drop("names on, every lift is fed"), "names on, every lift is fed", "text without digits always stays");
            Expect(check, "LL-3e", Drop("point(s), 2 board(s) of 7 lift(s) (0 with no clear spot)"), "point(s), 2 board(s) of 7 lift(s)",
                   "a word's \"(s)\" is no list to empty");
            Expect(check, "LL-3f", Drop(""), "", "an empty list");
        }

        // lines from a field log (Measurement diagnostics on): one hourly Riders [day] line, one Skiers summary, one junction line
        private static void RealLines(Func<bool, string, string, bool> check)
        {
            const string RidersHead = "Riders [day]: 17 day skiers in custody (0 on a ski day, 17 on a sightseeing outing), 0 skiing (0 on an outing); this load 17 taken in (0 on a ski day, 17 on a sightseeing outing; 0 outing skiers released), 27 boardings, 10 laps (0 skied down), 0 leaving, 0 released at the end of their day (0 at a run's end, 0 visits ended at the deadline)";
            const string RidersTail = ", 0 rerouted, 0 sent home from a line whose ride would end past closing + grace, 0 off at the base (coming down); latest deadline 16:30; walking groups: 121 passed over at the intercept (per pass; census: 8 distinct groups (27 members, 2 could ride, 0 with a pet), 15 distinct walkers passed over, 10 distinct solos taken in), 0 released from custody; 0 riders healed of Disembarking, 0 custody breaches; 0 line passes over budget (carried to the next frame); families: 2 taken (7 members), 2 in custody, 3 boardings after 1 regroup waits (0 timed out, 0 released early), 0 members dropped that could not reach the line, 0 apart, 0 went home together (0 timed out, 0 left at once at a closed lift, 0 sent home from a closed lift's base), 0 rebuilt at the load, 0 rejoined; boot walks: 0 to a line of 17 planned (17 refused at the start, 0 stale, 0 turned back in the lodge (the lift closed), 0 without a route, 0 too long), 0 arrived; 0 home (hidden instead: 0 without a route, 0 too long, 0 not standing in the corral, 0 hidden in a long line, 0 lodge gone, 0 walks off, 0 refused at the start), 0 home done; ways home (walked of all): line 0/0, top 0/0, base 0/0, party 0/0, run's end 0, lunch 0 (0 planned, 0 released at the base instead); lunch on: 0 at lunch (0 seated on decks / 0 inside (0 walking in; this load 0 sat down: 0 bench pose, 0 chair pose; 0 found the deck full, 0 at a lodge with no seats, 0 with no sitting clip; families 0 at one table, 0 apart; 0 seats held by town visitors at the last seat checks (0 seat finds this load); 0 deck rebuilds after vanilla made a lodge's props again, 0 lunchers moved to a new prop's seat (0 family holds with them), 0 stood up for a lost seat)), 0 lunches today of 0 day skiers in custody while lunch could start (0 at the first pass after 11:15, on runs included, 0 taken in by 13:45); this load 0 started (0 joined a family's, 0 joins refused, 0 family members left out, 0 went home first), skipped: 0 for no seat, 0 for no linked lodge, 0 for the day's end, 0 for a family apart; ended 0: 0 skied off, 0 to the base line, 0 to another lift, 0 home, 0 released (0 forced, 0 by the watchdog, 0 by the switch, 0 adopted at the load, 0 left to the heal); 0 started before the hungry minute, 0 takers missed lunch today (asked by 13:45), 0 arrived after lunch, 0 skipped it as too late; lunch starts: 0 at a base, 0 at a top; lunch asks: 0 at a base, 0 at a top, 0 board holds for the ask; lunch pass mean 0.004 ms, max 0.098 ms (0 ends in it) over 272 passes, 0 over a millisecond, first 0.003 ms; slowest end 0.000 ms; load gate: 0 skated up, 0 boarded without reaching the gate; lines now: 0 ready in line (0 drawn, 0 hidden), 0 not ready yet (on the way), 17 on the carriers at frame 8677361";
            string riders = Compact(RidersHead, RidersTail);
            Expect(check, "LL-4a", riders, RidersHead + "; latest deadline 16:30; walking groups: 121 passed over at the intercept (per pass; census: 8 distinct " +
                   "groups (27 members, 2 could ride), 15 distinct walkers passed over, 10 distinct solos taken in); families: 2 taken (7 members), 2 in custody, " +
                   "3 boardings after 1 regroup waits; boot walks: 0 to a line of 17 planned (17 refused at the start); " +
                   "lunch pass mean 0.004 ms, max 0.098 ms over 272 passes, first 0.003 ms; lines now: 17 on the carriers at frame 8677361",
                   "a field diagnostics line");
            check(riders.Length * 10 < (RidersHead.Length + RidersTail.Length) * 6, "LL-4b",
                  $"the field diagnostics line shrinks by over 40 % ({RidersHead.Length + RidersTail.Length} -> {riders.Length} chars)");

            const string SkiersHead = "Skiers: 34 on the runs, 0 walking; started 0, laps 0, home 0";
            const string SkiersTail = " (0 at a run that leads nowhere, 0 after a run-out), chained 0, run-outs to a line 0, rehosted 0, top transfers 0 (0 into a line, 0 refused, 0 re-planned, 0 released, 0 skipped for time), no run at the top 0, line refused 0, lost 0, boot walks 0 to a line (0 arrived, 0 released), 0 home (0 done), refused 0 cap / 0 per frame / 0 far / 0 no route / 0 late; routes 5 (3 detours, 2 road crossings, 0 blocked, 0 asks past the frame's build budget; 5 build steps (each within the frame's route time), 1 the most for one build; leg tests 464 run, 307 answered from the build's memo); 0 starts waited for the door, at frame 9195285; ability: picks by band: none yet; ribbon under the skis: 11 of 11 spines drawn (on), 6 joined end(s), 23 table builds; glides shown 0 / hidden 0 (shown at the spine 0), transfers shown 0 / hidden 0, routes demoted for a hidden glide 0";
            Expect(check, "LL-4c", Compact(SkiersHead, SkiersTail), SkiersHead + "; routes 5 (3 detours, 2 road crossings; 5 build steps (each within the frame's " +
                   "route time), 1 the most for one build; leg tests 464 run, 307 answered from the build's memo); at frame 9195285; ability: picks by band: none yet; " +
                   "ribbon under the skis: 11 of 11 spines drawn (on), 6 joined end(s), 23 table builds", "a field Skiers summary without diagnostics");

            const string SignsHead = "TrailSigns [junction]: 10 decision point(s) -> 10 gantr(ies)";
            const string SignsTail = " (34 blade(s), 0 on back faces, 0 paired, 0 row(s) merged), 0 with fewer than two rows, 0 with no clear spot (signpost kept), 0 beside trees (no tree-free spot), 0 by the relaxed clearances, 0 rows dropped; 7 board(s) of 7 lift(s) (0 with no clear spot); names on; lift lines 47: 2 sign(s) moved off, 0 dropped; stations: 1 moved off, 1 dropped; obstacles: 2 sign(s) moved off, 1 dropped, 0 by the relaxed clearances; 0 decision point(s) with no sign";
            Expect(check, "LL-4d", Compact(SignsHead, SignsTail), SignsHead + " (34 blade(s)); 7 board(s) of 7 lift(s); names on; lift lines 47: 2 sign(s) moved off; " +
                   "stations: 1 moved off, 1 dropped; obstacles: 2 sign(s) moved off, 1 dropped", "a field junction line");
        }

        private static void Helpers(Func<bool, string, string, bool> check)
        {
            Expect(check, "LL-5a", SkiResortMod.Systems.SkiLogLine.JoinNonzero(" + ", (0, "full"), (3, "reduced")), "3 reduced", "JoinNonzero: one part");
            Expect(check, "LL-5b", SkiResortMod.Systems.SkiLogLine.JoinNonzero(" + ", (1, "full"), (3, "reduced")), "1 full + 3 reduced", "JoinNonzero: two");
            Expect(check, "LL-5c", SkiResortMod.Systems.SkiLogLine.JoinNonzero(" + ", (0, "full"), (0, "reduced")), "", "JoinNonzero: none");

            Expect(check, "LL-6a", SkiResortMod.Systems.SkiLogLine.WithoutEntityIds("line SkiChairliftHV 52648:1 (PowerLinePrefab, id), sign 920817:12; at 11:15"),
                   "line SkiChairliftHV # (PowerLinePrefab, id), sign #; at #", "entity ids (and a clock time) read as #");
            Expect(check, "LL-6b", SkiResortMod.Systems.SkiLogLine.WithoutEntityIds("wheel (0, 3.55, 0.2), x1:2, 3:4b, 1.5:2"),
                   "wheel (0, 3.55, 0.2), x1:2, 3:4b, 1.5:2", "no id inside a word or a decimal");

            var S = SkiResortMod.Systems.SkiLogLine.NamedLine.Skip;
            var W = SkiResortMod.Systems.SkiLogLine.NamedLine.Wait;
            var O = SkiResortMod.Systems.SkiLogLine.NamedLine.Write;
            check(SkiResortMod.Systems.SkiLogLine.WaitForNames(0, true, 0, 1800) == S, "LL-7a", "no lifts: no line");
            check(SkiResortMod.Systems.SkiLogLine.WaitForNames(7, false, 64, 1800) == W, "LL-7b", "names not resolved yet: wait");
            check(SkiResortMod.Systems.SkiLogLine.WaitForNames(7, true, 64, 1800) == O, "LL-7c", "names resolved: write");
            check(SkiResortMod.Systems.SkiLogLine.WaitForNames(7, false, 1856, 1800) == O, "LL-7d",
                  "past the wait the line goes out with entity ids (silence must be impossible)");
        }

        private static void NotArmed(Func<bool, string, string, bool> check)
        {
            SkiResortMod.Systems.SkiLogLine.ResetForTests();
            try
            {
                string a = SkiResortMod.Systems.SkiLogLine.NotArmedLine("Towers [fit]", "MainMenu", 0);
                string b = SkiResortMod.Systems.SkiLogLine.NotArmedLine("LiftLine [tool]", "MainMenu", 0);
                check(a != null && a.Contains("NOT ARMED") && a.Contains("Towers [fit]") && b == null, "LL-8a",
                      "the main menu: one folded line for all, got [" + a + "] then [" + b + "]");
                string e = SkiResortMod.Systems.SkiLogLine.NotArmedLine("Grade [tool]", "Editor", 1);
                check(e == "Grade [tool]: NOT ARMED (mode Editor)", "LL-8b", "the Editor: the line of each system, got " + e);
                string c = SkiResortMod.Systems.SkiLogLine.NotArmedLine("Towers [fit]", "MainMenu", 1);
                string d = SkiResortMod.Systems.SkiLogLine.NotArmedLine("QuickRuns [tool]", "MainMenu", 1);
                check(c != null && d == null, "LL-8c", "back on the main menu after a load: the folded line once more");
            }
            finally
            {
                SkiResortMod.Systems.SkiLogLine.ResetForTests();
            }
        }

        private static void Repeats(Func<bool, string, string, bool> check)
        {
            string last = null;
            const string Run1 = "Skiers: 12 on the runs, 0 walking; started 40, laps 31, home 9, at frame 90112";
            const string Run2 = "Skiers: 12 on the runs, 0 walking; started 41, laps 33, home 9, at frame 94208";
            check(SkiResortMod.Systems.SkiLogLine.Changed(Run1, ref last) && last == Run1, "LL-9a", "the first line goes out");
            check(!SkiResortMod.Systems.SkiLogLine.Changed(Run1, ref last), "LL-9b", "paused: the same numbers and frame, no repeat");
            check(SkiResortMod.Systems.SkiLogLine.Changed(Run2, ref last) && last == Run2, "LL-9c", "the sim ran: a new frame goes out");
            check(!SkiResortMod.Systems.SkiLogLine.Changed(null, ref last) && last == Run2, "LL-9d", "no line: nothing, the last one stays");
            string sys = System.IO.File.ReadAllText(CatalogGuardTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.cs"));
            check(sys.Contains("if (SkiLogLine.Changed(line, ref m_SummaryLast))") && sys.Contains("m_SummaryLast = null;"), "LL-9e",
                  "the \"Skiers:\" summary goes through Changed and forgets its last line on load");
            string gear = System.IO.File.ReadAllText(CatalogGuardTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderGearSystem.cs"));
            check(gear.Contains("m_Simulation.frameIndex == m_LastLedgerFrame"), "LL-9f", "the \"Riders [gear]\" ledger skips a paused repeat");
        }
    }
}
