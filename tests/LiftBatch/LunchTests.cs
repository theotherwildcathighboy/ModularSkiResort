// LunchTests - the skier lunch break, 1.1 T351a (SkiLunchRules.cs, docs/research/1.1/T351-DESIGN.md section 8.1). Where-tags `lunch/...`.
// - LU-1 takers 600 permille (+-1 %) over 10,000 hashes; the hungry draw inside 11:15-13:15 with its mode at 12:15; the same hash gives
//        the same answer, a new day key a new one.
// - LU-2 MayLunch: never before hungry, never after 13:45, never past the deadline guard (walk there + stay + walk back + one ride),
//        never twice a day; uint-wrap safe.
// - LU-3 PickLodge: the nearest with room for the whole party; our lunchers and memo seats count; full or seats 0 -> none; ties by
//        entity index.
// - LU-4 Links: 200 m flat, the climb limit (a lodge above by more than 25 m is out, any lodge below is in), several stations per
//        lodge and lodges per station, ineligible (depot, merged, unknown tier) and unknown-area lodges out, other areas out.
// - LU-5 stays 45-75 game minutes; a party's stay is its key's (every member gets the same); end frames wrap-safe (AtOrAfter); walk frames.
// - LU-6 EndRoute: top -> ski off; base -> that line; station not usable -> another lift's line, none -> home; past the deadline ->
//        home; not a day rider -> release. SkiOutPoint 15 m toward the lodge.
// - LU-7 the party memo: holds for MemoFrames (= SkiPartyRules.CacheFrames), wrap-safe; a member joins only with MinJoinFrames left.
// - LU-8 the off plan (T350-OFF pattern): off or failed -> no decision, no memo, every lunch must end; on: only the end frame, an
//        adoption or the watchdog (LunchMaxFrames) end it. ClockAtLunch agrees with the custody draw.
// - LU-9 PartySeats (critique H1): only members that still need lunch and can come take a seat; lunched, going home and out-of-custody
//        members take none; one that needs lunch and cannot come makes the party not together (no decision: M1). At least 1.
// - LU-10 JoinGuard (critique M4): a joiner needs the party's end + walk back + one ride at or before its own deadline; wrap-safe.
// - LU-11 MustEnd with the rider's own deadline past (critique M4): ends at once, on or off.
// - LU-12 the decide lead (r12): half the gap to the next decision point, capped at 90 min; lead 0 = the old rule; 11:15-13:45 holds.
// - LU-13 PickLodgeBySeats (r12): one lodge in reach = PickLodge; a draw weighted by free seats within ReachExtraM of the nearest with
//        room on half the draws (the nearest on the rest); never a full lodge or one out of reach; any list order; PickDraw is stable.
// - LU-14 HoldForAsk (r12/lunch2, test slot 7): a ready taker in a base line waits for its ask in 11:15-13:45 only; never when the
//        lunch break is off (1.0.5 boarding), asked at this arrival, lunched today, a non-taker, or AskHoldFrames after it was ready.
// - LU-15 NotTooLate / LateStayMinutes (r14/lunch3, test slot 8): no lunch over LateMinutes after the hungry minute; a late lunch ends
//        with its slot (hungry minute + stay), at least LateStayMinMinutes.
// - LU-16 LunchWindowTally (r52, diagnostics): the day skiers in custody while lunch could start (custody at the first pass after
//        11:15 + taken in by 13:45); frozen after 13:45, empty on a new day, never negative.
// - LU-17 the deck seat picker (r102, visible lunch on the lodge's own seats): free seats only, a family at one table where the seats
//        allow (holds, the table of a seated member), seats no town visitor can reach first, a visitor's seat never, the tightest fit for a
//        solo, a full deck -> -1 (inside), deterministic; the sitting pose by the styles' mask; the mask bits pinned to the game-surface lock.
// - LU-18 the lunch counters (r102, diagnostics only): "missed" only for takers asked inside the window and not too late, the rest
//        "arrived after lunch"; the window denominator counts the day skiers on runs too.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LunchTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Lu1Draws();
            Lu2MayLunch();
            Lu3PickLodge();
            Lu4Links();
            Lu5Stays();
            Lu6EndRoute();
            Lu7Memo();
            Lu8Off();
            Lu9PartySeats();
            Lu10JoinGuard();
            Lu11PastDeadline();
            Lu12Lead();
            Lu13BySeats();
            Lu14HoldForAsk();
            Lu15Late();
            Lu16Window();
            Lu17DeckSeats();
            Lu18Counters();
            s_Check = null;
        }

        /// <summary>A deck: <paramref name="sizes"/> seats per table (one group each), <paramref name="reach"/> marks the tables a town
        /// visitor can reach.</summary>
        private static List<LunchDeckSeatIn> Deck(int[] sizes, bool[] reach = null)
        {
            var seats = new List<LunchDeckSeatIn>();
            for (int g = 0; g < sizes.Length; g++)
                for (int k = 0; k < sizes[g]; k++)
                    seats.Add(new LunchDeckSeatIn(g, false, false, false, reach != null && reach[g], false));
            return seats;
        }

        private static void TakeSeats(List<LunchDeckSeatIn> seats, params int[] idx)
        {
            foreach (int i in idx)
            {
                LunchDeckSeatIn s = seats[i];
                s.Taken = true;
                seats[i] = s;
            }
        }

        /// <summary>LU-17 (r102, docs/research/1.1/deck-lunch/RESEARCH.md option 1): the deck seat picker.</summary>
        private static void Lu17DeckSeats()
        {
            const string W = "lunch/LU-17";
            // the mask bits: ActivityMask(type) = 1 << (type - 1); the type values pinned to the game-surface lock's ActivityType row
            s_Check(SkiLunchRules.BenchSittingBit == 1u << 3 && SkiLunchRules.JoyRideSittingBit == 1u << 26, W, "mask bits of types 4 and 27");
            string lockPath = CatalogTests.RepoFile("tools/game-surface.lock");
            string lockText = System.IO.File.Exists(lockPath) ? System.IO.File.ReadAllText(lockPath) : "";
            s_Check(lockText.Contains($"BenchSitting={SkiLunchRules.BenchSittingType} ") && lockText.Contains($"JoyRideSitting={SkiLunchRules.JoyRideSittingType} "),
                    W, "BenchSittingType / JoyRideSittingType equal Game.Prefabs.ActivityType in tools/game-surface.lock");
            s_Check(SkiLunchRules.SitPoseOf(SkiLunchRules.BenchSittingBit | SkiLunchRules.JoyRideSittingBit) == LunchSitPose.Bench &&
                    SkiLunchRules.SitPoseOf(SkiLunchRules.JoyRideSittingBit | 1u) == LunchSitPose.JoyRide &&
                    SkiLunchRules.SitPoseOf(1u | 2u) == LunchSitPose.Inside && SkiLunchRules.SitPoseOf(0u) == LunchSitPose.Inside, W,
                    "the pose: bench when every style has BenchSitting, else the chair pose, else inside");

            s_Check(SkiLunchRules.PickDeckSeat(new List<LunchDeckSeatIn>(), -1, 1, true, out bool t0) == -1 && !t0 &&
                    SkiLunchRules.PickDeckSeat(null, -1, 1, true, out _) == -1, W, "no seats: -1 (inside)");

            // tables of 4, 2 and a bench of 2 (indexes 0-3, 4-5, 6-7)
            var d = Deck(new[] { 4, 2, 2 });
            int p = SkiLunchRules.PickDeckSeat(d, -1, 1, false, out bool tog);
            s_Check(p == 4 && tog, W, $"a solo on an empty deck: the tightest table, lower index (seat 4, got {p})");
            TakeSeats(d, 0, 1, 2);
            p = SkiLunchRules.PickDeckSeat(d, -1, 1, false, out _);
            s_Check(p == 3, W, $"a solo fills a started table first (seat 3: the last free one of table 0, got {p})");
            d = Deck(new[] { 4, 2, 2 });
            p = SkiLunchRules.PickDeckSeat(d, -1, 4, false, out tog);
            s_Check(p == 0 && tog, W, "a family of 4: the table of 4");
            p = SkiLunchRules.PickDeckSeat(d, -1, 3, false, out tog);
            s_Check(p == 0 && tog, W, "a family of 3: the only table with room for 3");
            p = SkiLunchRules.PickDeckSeat(d, -1, 5, false, out tog);
            s_Check(p == 0 && !tog, W, "a family of 5 (no table of 5): the table with the most free seats, not together");
            p = SkiLunchRules.PickDeckSeat(d, -1, 2, false, out tog);
            s_Check(p == 4 && tog, W, "a family of 2: a table of 2 (the table of 4 stays for a bigger family)");

            // a seated member's table first, even when another table fits better
            d = Deck(new[] { 4, 2 });
            TakeSeats(d, 0);
            p = SkiLunchRules.PickDeckSeat(d, 0, 1, false, out tog);
            s_Check(p == 1 && tog, W, "a member joins the table of a seated member (seat 1, not the table of 2)");
            TakeSeats(d, 1, 2, 3);
            p = SkiLunchRules.PickDeckSeat(d, 0, 1, false, out tog);
            s_Check(p == 4 && !tog, W, "that table full: another table, apart");

            // holds: the first member holds seats for the family; another family skips them, the family takes them
            d = Deck(new[] { 4, 4 });
            p = SkiLunchRules.PickDeckSeat(d, -1, 3, false, out _);
            var holds = new List<int>();
            SkiLunchRules.DeckHolds(d, p, 3, false, holds);
            s_Check(p == 0 && holds.Count == 2 && holds[0] == 1 && holds[1] == 2, W, "a family of 3 at seat 0 holds seats 1 and 2");
            var other = new List<LunchDeckSeatIn>(d);
            var mine = new List<LunchDeckSeatIn>(d);
            TakeSeats(other, 0);
            TakeSeats(mine, 0);
            foreach (int h in holds)
            {
                LunchDeckSeatIn o = other[h];
                o.HeldOther = true;
                other[h] = o;
                LunchDeckSeatIn m = mine[h];
                m.HeldMine = true;
                mine[h] = m;
            }
            p = SkiLunchRules.PickDeckSeat(other, -1, 1, false, out _);
            s_Check(p == 3, W, $"a solo skips the held seats (seat 3, got {p})");
            p = SkiLunchRules.PickDeckSeat(other, -1, 2, false, out tog);
            s_Check(p == 4 && tog, W, "another family of 2: the empty table (the held seats are not free)");
            p = SkiLunchRules.PickDeckSeat(mine, 0, 1, false, out tog);
            s_Check(p == 1 && tog, W, "the family's next member: its held seat");
            holds.Clear();
            SkiLunchRules.DeckHolds(Deck(new[] { 12 }), 0, 12, false, holds);
            s_Check(holds.Count == SkiLunchRules.DeckHoldMax, W, $"at most DeckHoldMax ({SkiLunchRules.DeckHoldMax}) holds");
            holds.Clear();
            SkiLunchRules.DeckHolds(Deck(new[] { 4 }), 0, 1, false, holds);
            s_Check(holds.Count == 0, W, "a solo holds nothing");

            // town visitors: reachable tables last, never a visitor's seat
            d = Deck(new[] { 4, 4 }, new[] { true, false });
            p = SkiLunchRules.PickDeckSeat(d, -1, 4, true, out tog);
            s_Check(p == 4 && tog, W, "a family of 4: the table no town visitor reaches");
            p = SkiLunchRules.PickDeckSeat(d, -1, 1, false, out _);
            s_Check(p == 4, W, "reachable seats are not open before the visitors were read (allowReachable false)");
            d = Deck(new[] { 2, 4 }, new[] { false, true });
            p = SkiLunchRules.PickDeckSeat(d, -1, 4, true, out tog);
            s_Check(p == 2 && tog, W, "room for the whole family beats reachability (the reachable table of 4)");
            p = SkiLunchRules.PickDeckSeat(d, -1, 4, false, out tog);
            s_Check(p == 0 && !tog, W, "without the visitor read: the unreachable table of 2, apart (the caller then reads the visitors)");
            for (int i = 2; i < 6; i++)
            {
                LunchDeckSeatIn s = d[i];
                s.VanillaBusy = i != 5;
                d[i] = s;
            }
            p = SkiLunchRules.PickDeckSeat(d, -1, 1, true, out _);
            s_Check(p == 0, W, "a solo: the unreachable table first");
            TakeSeats(d, 0, 1);
            p = SkiLunchRules.PickDeckSeat(d, -1, 1, true, out _);
            s_Check(p == 5, W, $"a town visitor keeps its seat: only seat 5 is open (got {p})");
            TakeSeats(d, 5);
            s_Check(SkiLunchRules.PickDeckSeat(d, -1, 1, true, out _) == -1, W, "every seat taken or a visitor's: -1 (inside)");

            // a lunch hour on one deck: no seat twice, families at one table while a table has room, the rest inside
            int[] families = { 3, 1, 4, 2, 1, 1, 2, 3, 1, 1 };
            d = Deck(new[] { 4, 4, 2, 2 }, new[] { false, true, false, false });
            int seated = 0, inside = 0, apartFamilies = 0;
            bool twice = false;
            var used = new HashSet<int>();
            for (int f = 0; f < families.Length; f++)
            {
                int size = families[f], table = -1;
                var myHolds = new List<int>();
                for (int m = 0; m < size; m++)
                {
                    var view = new List<LunchDeckSeatIn>(d);
                    foreach (int h in myHolds)
                    {
                        LunchDeckSeatIn s = view[h];
                        s.HeldMine = true;
                        view[h] = s;
                    }
                    int seat = SkiLunchRules.PickDeckSeat(view, table, size - m, true, out bool together);
                    if (seat < 0)
                    {
                        inside++;
                        continue;
                    }
                    twice |= !used.Add(seat);
                    if (m == 0)
                    {
                        SkiLunchRules.DeckHolds(view, seat, size, true, myHolds);
                        if (!together && size > 1)
                            apartFamilies++;
                    }
                    myHolds.Remove(seat);
                    table = d[seat].Group;
                    TakeSeats(d, seat);
                    seated++;
                }
            }
            s_Check(!twice, W, "a lunch hour: no seat taken twice");
            s_Check(seated == 12 && inside == 19 - 12, W, $"the 12 seats fill, the rest stays inside (seated {seated}, inside {inside})");
            s_Check(apartFamilies == 0, W, $"every family that found a seat sits at one table ({apartFamilies} apart)");
            var again = Deck(new[] { 4, 4, 2, 2 }, new[] { false, true, false, false });
            TakeSeats(again, 0, 5);
            s_Check(SkiLunchRules.PickDeckSeat(again, -1, 2, true, out _) == SkiLunchRules.PickDeckSeat(again, -1, 2, true, out _), W, "deterministic");
        }

        /// <summary>LU-18 (r102, the r100 B day: "74 takers missed lunch" while ~106 arrived after the window; 75 + 21 + 7 = 103 of 91): the
        /// lunch counters are diagnostics only and must add up.</summary>
        private static void Lu18Counters()
        {
            const string W = "lunch/LU-18";
            s_Check(SkiLunchRules.MissKindAfterWindow(true, false) == LunchMissKind.Missed, W, "asked inside the window, not late: missed");
            s_Check(SkiLunchRules.MissKindAfterWindow(false, false) == LunchMissKind.AfterLunch, W, "never asked inside the window: arrived after lunch");
            s_Check(SkiLunchRules.MissKindAfterWindow(true, true) == LunchMissKind.Late && SkiLunchRules.MissKindAfterWindow(false, true) == LunchMissKind.Late,
                    W, "too late stays too late (never counted twice)");
            // the r100 B shape: 103 takers decided in the window, 106 came after it; 91 in the table at the open, 12 more skiing a run
            int missed = 0, after = 0, late = 0;
            for (int k = 0; k < 209; k++)
            {
                bool asked = k < 103, tooLate = k >= 82 && k < 103;
                switch (SkiLunchRules.MissKindAfterWindow(asked, tooLate))
                {
                    case LunchMissKind.Missed: missed++; break;
                    case LunchMissKind.AfterLunch: after++; break;
                    default: late++; break;
                }
            }
            s_Check(missed == 82 && late == 21 && after == 106, W, $"one kind per taker (missed {missed}, late {late}, after lunch {after})");
            int skiers = LunchWindowTally.CustodyDaySkiers(96, 5, 15, 3);
            s_Check(skiers == 103, W, $"the denominator: 91 claimed in the table + 12 claimed on runs = 103 (got {skiers})");
            s_Check(LunchWindowTally.CustodyDaySkiers(2, 5, 1, 4) == 0 && LunchWindowTally.CustodyDaySkiers(0, 0, 7, 0) == 7, W,
                    "never negative; skiers on runs alone count");
            s_Check(75 + 21 + 7 <= skiers, W, "r100 B: lunches + too late + no link fit the denominator once the runs count");
        }

        /// <summary>LU-16 (r52, the r45 check: 28 lunches against 162 skiers taken in, but only about 52 of them came before 13:45): the
        /// lunch window tally counts the day skiers in custody at the first pass after 11:15 once, adds the skiers taken in until 13:45,
        /// freezes after 13:45 and starts empty on a new day.</summary>
        private static void Lu16Window()
        {
            const string W = "lunch/LU-16";
            const int day = 42;
            LunchWindowTally t = LunchWindowTally.None;
            s_Check(t.Skiers == 0 && !t.Seen, W, "a new tally is empty");
            s_Check(!t.Tick(day, 9 * 60, 20) && !t.Tick(day, SkiLunchRules.HungryFromMinute - 1, 25) && !t.Seen, W, "before 11:15: no open");
            bool opens = t.Tick(day, SkiLunchRules.HungryFromMinute, 30);
            if (opens)
                t.Open(38, 30);
            s_Check(opens && t.Seen && t.AtOpen == 38 && t.Taken == 0, W, "the first pass at 11:15 opens it with the custody count (38)");
            s_Check(!t.Tick(day, 12 * 60, 40) && t.Taken == 10 && t.Skiers == 48, W, "taken in since the open: 10, skiers 48");
            s_Check(!t.Tick(day, SkiLunchRules.LastStartMinute, 44) && t.Taken == 14, W, "13:45 still counts: 14");
            s_Check(!t.Tick(day, SkiLunchRules.LastStartMinute + 1, 90) && !t.Tick(day, 20 * 60, 160) && t.Taken == 14 && t.Skiers == 52, W,
                    "after 13:45 the tally freezes (afternoon and night arrivals could not lunch): 52");
            s_Check(!t.Tick(day + 1, 8 * 60, 170) && t.Skiers == 0 && !t.Seen, W, "a new day starts empty");
            s_Check(t.Tick(day + 1, 13 * 60, 170), W, "a load or a late first pass inside the window opens it there");
            t.Open(-3, 170);
            s_Check(t.AtOpen == 0 && !t.Tick(day + 1, 13 * 60 + 5, 165) && t.Taken == 0, W, "never negative (a counter below its base counts 0)");
            s_Check(SkiLunchRules.InAskWindow(SkiLunchRules.HungryFromMinute) && SkiLunchRules.InAskWindow(SkiLunchRules.LastStartMinute) &&
                    !SkiLunchRules.InAskWindow(SkiLunchRules.HungryFromMinute - 1) && !SkiLunchRules.InAskWindow(SkiLunchRules.LastStartMinute + 1),
                    W, "InAskWindow = 11:15-13:45 (HoldForAsk's and LunchAskOpen's window)");
        }

        /// <summary>LU-15 (r14/lunch3, test slot 8: the busiest lunch hour 13:30-14:30): no lunch over LateMinutes after the hungry
        /// minute; a late lunch ends with its own slot (the hungry minute + the stay), at least LateStayMinMinutes; on time or early keeps
        /// the stay.</summary>
        private static void Lu15Late()
        {
            const string W = "lunch/LU-15";
            const int hungry = 12 * 60 + 10;
            int late = SkiLunchRules.LateMinutes, min = SkiLunchRules.LateStayMinMinutes;
            s_Check(SkiLunchRules.NotTooLate(hungry - 60, hungry) && SkiLunchRules.NotTooLate(hungry, hungry), W, "early (the lead) and on time: allowed");
            s_Check(SkiLunchRules.NotTooLate(hungry + late, hungry) && !SkiLunchRules.NotTooLate(hungry + late + 1, hungry), W,
                    $"up to {late} min late, not {late + 1}");
            s_Check(SkiLunchRules.NotTooLate(hungry + 60, hungry, 60) && !SkiLunchRules.NotTooLate(hungry + 1, hungry, 0) &&
                    !SkiLunchRules.NotTooLate(hungry + 1, hungry, -5), W, "the lateMinutes parameter (a negative one counts as 0)");
            s_Check(late >= 30 && late <= 60, W, $"LateMinutes {late} in 30-60 (the sim's tested range, LT-7)");
            s_Check(SkiLunchRules.LateStayMinutes(hungry - 30, hungry, 40) == 40 && SkiLunchRules.LateStayMinutes(hungry, hungry, 40) == 40, W,
                    "early and on time: the own stay");
            s_Check(SkiLunchRules.LateStayMinutes(hungry + 10, hungry, 40) == 30, W, "10 min late: ends with the slot (30 min)");
            s_Check(SkiLunchRules.LateStayMinutes(hungry + 30, hungry, 40) == min && SkiLunchRules.LateStayMinutes(hungry + 45, hungry, 30) == min, W,
                    $"late past the slot: at least {min} min");
            for (int m = hungry - 90; m <= hungry + 120; m++)
                foreach (int stay in new[] { 30, 40, 50 })
                {
                    int s = SkiLunchRules.LateStayMinutes(m, hungry, stay);
                    if (!(s >= min && s <= stay && (m <= hungry || m + s == math.max(hungry + stay, m + min))))
                    {
                        s_Check(false, W, $"stay {s} at {m} for hungry {hungry}, stay {stay}");
                        return;
                    }
                }
            s_Check(true, W, "every start: stay in [min, own], a late lunch ends at max(slot end, start + min)");
        }

        private static void Lu1Draws()
        {
            const string W = "lunch/LU-1";
            int takers = 0;
            var hist = new int[24 * 60];
            long sum = 0;
            int n = 10000, outside = 0, newDay = 0;
            for (int i = 0; i < n; i++)
            {
                int idx = 1000 + i * 7, ver = 1 + (i % 3);
                if (SkiLunchRules.IsTaker(idx, ver, 42))
                    takers++;
                int h = SkiLunchRules.HungryMinute(idx, ver, 42);
                if (h < SkiLunchRules.HungryFromMinute || h > SkiLunchRules.HungryToMinute)
                    outside++;
                else
                    hist[h]++;
                sum += h;
                s_Check(SkiLunchRules.IsTaker(idx, ver, 42) == SkiLunchRules.IsTaker(idx, ver, 42) &&
                        SkiLunchRules.HungryMinute(idx, ver, 42) == h, W, "unstable draw " + idx);
                if (SkiLunchRules.HungryMinute(idx, ver, 43) != h)
                    newDay++;
            }
            int want = SkiLunchRules.TakerPermille * 10;
            s_Check(takers >= want - 100 && takers <= want + 100, W, "takers " + takers + " of 10000 (TakerPermille " + SkiLunchRules.TakerPermille + ")");
            int clock = 0, notSubset = 0;
            for (int i = 0; i < n; i++)
            {
                bool c = SkiLunchRules.IsTaker(1000 + i * 7, 1 + (i % 3), 42, SkiLunchRules.ClockTakerPermille);
                clock += c ? 1 : 0;
                notSubset += c && !SkiLunchRules.IsTaker(1000 + i * 7, 1 + (i % 3), 42) ? 1 : 0;
            }
            s_Check(clock >= SkiLunchRules.ClockTakerPermille * 10 - 100 && clock <= SkiLunchRules.ClockTakerPermille * 10 + 100 && notSubset == 0 &&
                    SkiLunchRules.ClockTakerPermille <= SkiLunchRules.TakerPermille, W,
                    $"r14: clock takers {clock} of 10000 (ClockTakerPermille {SkiLunchRules.ClockTakerPermille}), all of them custody takers ({notSubset} not)");
            s_Check(outside == 0, W, "hungry outside 11:15-13:15: " + outside);
            double mean = sum / (double)n;
            s_Check(math.abs(mean - (12 * 60 + 15)) < 2.0, W, "hungry mean " + mean.ToString("0.0"));
            // the mode: the 10-minute bucket around 12:15 holds the most draws
            int Bucket(int from) { int c = 0; for (int m = from; m < from + 10; m++) c += hist[m]; return c; }
            int mid = Bucket(12 * 60 + 10);
            s_Check(mid > Bucket(SkiLunchRules.HungryFromMinute) * 4 && mid > Bucket(SkiLunchRules.HungryToMinute - 9) * 4 &&
                    mid > Bucket(11 * 60 + 40) && mid > Bucket(12 * 60 + 40), W, "no mode at 12:15 (" + mid + ")");
            s_Check(newDay > n * 9 / 10, W, "a new day keeps the draw for " + (n - newDay));
        }

        private static void Lu2MayLunch()
        {
            const string W = "lunch/LU-2";
            const int hungry = 12 * 60;
            uint walk = SkiLunchRules.WalkFrames(150f), stay = SkiLunchRules.StayFrames(40), ride = 3000u;
            foreach (uint now in new[] { 1000u, uint.MaxValue - 5000u })
            {
                uint need = unchecked(now + walk + stay + walk + ride);
                s_Check(SkiLunchRules.MayLunch(now, hungry, hungry, false, walk, stay, ride, need), W, "exactly at the guard, now " + now);
                s_Check(SkiLunchRules.MayLunch(now, hungry + 20, hungry, false, walk, stay, ride, unchecked(need + 99999u)), W, "well inside");
                s_Check(!SkiLunchRules.MayLunch(now, hungry - 1, hungry, false, walk, stay, ride, unchecked(need + 99999u)), W, "before hungry");
                s_Check(!SkiLunchRules.MayLunch(now, SkiLunchRules.LastStartMinute + 1, hungry, false, walk, stay, ride, unchecked(need + 99999u)),
                        W, "after 13:45");
                s_Check(SkiLunchRules.MayLunch(now, SkiLunchRules.LastStartMinute, hungry, false, walk, stay, ride, unchecked(need + 99999u)),
                        W, "at 13:45");
                s_Check(!SkiLunchRules.MayLunch(now, hungry, hungry, false, walk, stay, ride, unchecked(need - 1u)), W, "one frame past the guard");
                s_Check(!SkiLunchRules.MayLunch(now, hungry, hungry, true, walk, stay, ride, unchecked(need + 99999u)), W, "twice a day");
            }
        }

        /// <summary>LU-12 (r12, slot 6 finding 1): the decide lead. Half the gap to the rider's next decision point, capped at 90 minutes;
        /// lead 0 is the old rule; the window 11:15-13:45 holds whatever the lead; a negative lead counts as 0.</summary>
        private static void Lu12Lead()
        {
            const string W = "lunch/LU-12";
            double fpm = SkiLunchRules.FramesPerMinute;
            s_Check(SkiLunchRules.LeadMinutes(0u) == 0, W, "no gap -> lead 0");
            s_Check(SkiLunchRules.LeadMinutes((uint)math.ceil(60 * fpm)) == 30, W, "a 60-minute gap -> lead 30");
            s_Check(SkiLunchRules.LeadMinutes((uint)math.floor(60 * fpm) - 1u) == 29, W, "just under a 60-minute gap -> lead 29 (rounded down)");
            s_Check(SkiLunchRules.LeadMinutes((uint)math.ceil(174 * fpm)) == 87, W, "the Gully ride (2.9 h) -> lead 87");
            s_Check(SkiLunchRules.LeadMinutes(uint.MaxValue) == SkiLunchRules.MaxLeadMinutes, W, "a huge gap -> the 90-minute cap");
            const int hungry = 12 * 60 + 30;
            s_Check(SkiLunchRules.HungryAt(hungry, hungry, 0) && !SkiLunchRules.HungryAt(hungry - 1, hungry, 0), W, "lead 0 = the old rule");
            s_Check(SkiLunchRules.HungryAt(12 * 60, hungry, 30) && !SkiLunchRules.HungryAt(12 * 60 - 1, hungry, 30), W,
                    "lead 30: from 12:00 for a 12:30 hunger, not 11:59");
            s_Check(!SkiLunchRules.HungryAt(SkiLunchRules.HungryFromMinute - 1, SkiLunchRules.HungryFromMinute + 5, 90), W,
                    "never before 11:15, whatever the lead");
            s_Check(SkiLunchRules.HungryAt(SkiLunchRules.HungryFromMinute, SkiLunchRules.HungryFromMinute + 5, 90), W, "at 11:15 with a lead");
            s_Check(!SkiLunchRules.HungryAt(SkiLunchRules.LastStartMinute + 1, hungry, 90), W, "never after 13:45");
            s_Check(!SkiLunchRules.HungryAt(hungry - 1, hungry, -20), W, "a negative lead counts as 0");
            uint walk = SkiLunchRules.WalkFrames(150f), stay = SkiLunchRules.StayFrames(40), ride = 3000u;
            uint need = 1000u + walk + stay + walk + ride;
            s_Check(SkiLunchRules.MayLunch(1000u, hungry - 20, hungry, false, walk, stay, ride, need, 30), W, "MayLunch takes the lead");
            s_Check(!SkiLunchRules.MayLunch(1000u, hungry - 20, hungry, false, walk, stay, ride, need), W, "MayLunch's default lead is 0");
            s_Check(!SkiLunchRules.MayLunch(1000u, hungry - 20, hungry, false, walk, stay, ride, need - 1u, 30), W,
                    "the deadline guard holds with a lead");
            s_Check(!SkiLunchRules.MayLunch(1000u, hungry - 20, hungry, true, walk, stay, ride, need, 30), W, "never twice a day with a lead");
        }

        /// <summary>LU-14 (r12/lunch2, test slot 7: every lunch at the Mid lodge): the board pass holds a ready taker in a base line until the
        /// line pass asked it. Off (the lunch break off or the line pass off) never holds: the 1.0.5 boarding. The window is the lunch
        /// window; the hold ends at the ask, a lunch today, or AskHoldFrames (wrap-safe).</summary>
        private static void Lu14HoldForAsk()
        {
            const string W = "lunch/LU-14";
            const int noon = 12 * 60;
            const uint ready = 5000u;
            s_Check(SkiLunchRules.HoldForAsk(true, noon, false, false, true, ready, ready), W, "a taker ready now, not asked: held");
            s_Check(!SkiLunchRules.HoldForAsk(false, noon, false, false, true, ready, ready), W, "lunch break off: never held (1.0.5 boarding)");
            s_Check(!SkiLunchRules.HoldForAsk(true, noon, true, false, true, ready, ready), W, "asked at this arrival: boards");
            s_Check(!SkiLunchRules.HoldForAsk(true, noon, false, true, true, ready, ready), W, "lunched today: boards");
            s_Check(!SkiLunchRules.HoldForAsk(true, noon, false, false, false, ready, ready), W, "not a taker: boards");
            s_Check(SkiLunchRules.HoldForAsk(true, SkiLunchRules.HungryFromMinute, false, false, true, ready, ready) &&
                    !SkiLunchRules.HoldForAsk(true, SkiLunchRules.HungryFromMinute - 1, false, false, true, ready, ready), W, "from 11:15, not 11:14");
            s_Check(SkiLunchRules.HoldForAsk(true, SkiLunchRules.LastStartMinute, false, false, true, ready, ready) &&
                    !SkiLunchRules.HoldForAsk(true, SkiLunchRules.LastStartMinute + 1, false, false, true, ready, ready), W, "to 13:45, not 13:46");
            s_Check(SkiLunchRules.HoldForAsk(true, noon, false, false, true, ready + SkiLunchRules.AskHoldFrames - 1u, ready) &&
                    !SkiLunchRules.HoldForAsk(true, noon, false, false, true, ready + SkiLunchRules.AskHoldFrames, ready), W,
                    "held at most AskHoldFrames after it was ready");
            s_Check(!SkiLunchRules.HoldForAsk(true, noon, false, false, true, ready - 1u, ready), W, "not ready yet: not this rule (it is not boarding)");
            uint wrapReady = uint.MaxValue - 10u;
            s_Check(SkiLunchRules.HoldForAsk(true, noon, false, false, true, unchecked(wrapReady + 20u), wrapReady) &&
                    !SkiLunchRules.HoldForAsk(true, noon, false, false, true, unchecked(wrapReady + SkiLunchRules.AskHoldFrames), wrapReady), W,
                    "wrap-safe");
            s_Check(SkiLunchRules.AskHoldFrames >= 256u && SkiLunchRules.AskHoldFrames <= 2048u, W,
                    "the cap covers a few line passes at 8x (16 render frames, about 128 simulation frames each) and stays under 12 game minutes");
        }

        /// <summary>LU-13 (r12, slot 6: a 300-seat lodge that was no station's nearest stayed empty): the seat-weighted pick.</summary>
        private static void Lu13BySeats()
        {
            const string W = "lunch/LU-13";
            var a = new LunchCandidate(10, 80f, 100, 70, 0, 0);    // 30 free, the nearest
            var g = new LunchCandidate(20, 150f, 300, 111, 0, 0);  // 189 free, 70 m farther
            var far = new LunchCandidate(30, 80f + SkiLunchRules.ReachExtraM + 1f, 500, 0, 0, 0);   // just out of reach
            var full = new LunchCandidate(40, 90f, 50, 50, 0, 0);

            var one = new List<LunchCandidate> { a, far, full };
            bool same = true;
            for (uint d = 0; d < 2000; d++)
                same &= SkiLunchRules.PickLodgeBySeats(one, 1, d * 2654435761u) == SkiLunchRules.PickLodge(one, 1);
            s_Check(same, W, "one lodge in reach (the other out of reach, one full): always PickLodge's pick");

            var two = new List<LunchCandidate> { a, g, far, full };
            var rev = new List<LunchCandidate> { full, far, g, a };
            int toG = 0, n = 10000;
            bool order = true, never = true;
            for (int i = 0; i < n; i++)
            {
                uint draw = SkiLunchRules.PickDraw(5000 + i, 1, 24338);
                int p = SkiLunchRules.PickLodgeBySeats(two, 1, draw), q = SkiLunchRules.PickLodgeBySeats(rev, 1, draw);
                order &= p >= 0 && q >= 0 && two[p].Key == rev[q].Key;
                never &= two[p].Key == 10 || two[p].Key == 20;
                if (two[p].Key == 20)
                    toG++;
            }
            double share = (double)toG / n, want = 0.5 * 189.0 / (189 + 30);
            s_Check(Math.Abs(share - want) <= 0.02, W,
                    $"two lodges in reach: the big one takes {share:P1} (half the draws by free seats, 189 of 219: {want:P1}, +-2 points)");
            s_Check(order, W, "the same draw picks the same lodge in any list order");
            s_Check(never, W, "never a full lodge, never one out of reach");

            var party = new List<LunchCandidate> { a, new LunchCandidate(20, 150f, 300, 298, 0, 0) };   // 2 free: no room for 3
            bool small = true;
            for (uint d = 0; d < 500; d++)
                small &= SkiLunchRules.PickLodgeBySeats(party, 3, d * 40503u) == 0;
            s_Check(small, W, "a lodge without room for the whole party is not drawn");

            var nearFull = new List<LunchCandidate> { new LunchCandidate(1, 20f, 10, 10, 0, 0), new LunchCandidate(2, 120f, 50, 0, 0, 0),
                                                      new LunchCandidate(3, 260f, 50, 0, 0, 0) };
            bool fromRoom = false;
            for (uint d = 0; d < 500; d++)
                fromRoom |= SkiLunchRules.PickLodgeBySeats(nearFull, 1, d * 2246822519u) == 2;
            s_Check(fromRoom, W, "the reach counts from the nearest lodge with room (a full lodge at 20 m does not shrink it)");
            s_Check(SkiLunchRules.PickLodgeBySeats(new List<LunchCandidate> { full }, 1, 7u) == -1, W, "no room anywhere: -1");
            s_Check(SkiLunchRules.PickDraw(77, 3, 24338) == SkiLunchRules.PickDraw(77, 3, 24338) &&
                    SkiLunchRules.PickDraw(77, 3, 24338) != SkiLunchRules.PickDraw(77, 3, 24339), W, "PickDraw: stable per skier and day");
        }

        private static void Lu3PickLodge()
        {
            const string W = "lunch/LU-3";
            var c = new List<LunchCandidate>
            {
                new LunchCandidate(30, 50f, 40, 38, 0, 0),    // near, 2 seats left
                new LunchCandidate(20, 120f, 40, 10, 5, 3),   // farther, room
                new LunchCandidate(10, 120f, 40, 10, 5, 3),   // same distance, lower index
            };
            s_Check(SkiLunchRules.PickLodge(c, 1) == 0, W, "solo: the nearest");
            s_Check(SkiLunchRules.PickLodge(c, 2) == 0, W, "party of 2 fits the last 2 seats");
            s_Check(SkiLunchRules.PickLodge(c, 3) == 2, W, "party of 3: the next, ties by entity index");
            c[0] = new LunchCandidate(30, 50f, 40, 38, 1, 0);
            s_Check(SkiLunchRules.PickLodge(c, 2) == 2, W, "our lunchers count");
            c[0] = new LunchCandidate(30, 50f, 40, 38, 0, 1);
            s_Check(SkiLunchRules.PickLodge(c, 2) == 2, W, "memo seats count");
            var full = new List<LunchCandidate> { new LunchCandidate(1, 10f, 20, 20, 0, 0), new LunchCandidate(2, 20f, 0, 0, 0, 0),
                                                  new LunchCandidate(3, 30f, -1, 0, 0, 0) };
            s_Check(SkiLunchRules.PickLodge(full, 1) == -1, W, "full, seats 0, seats unknown -> none");
            s_Check(SkiLunchRules.PickLodge(new List<LunchCandidate>(), 1) == -1, W, "no candidate");
            s_Check(SkiLunchRules.HasRoom(10, -3, 0, 0, 10), W, "negative others read as 0");
            s_Check(!SkiLunchRules.HasRoom(10, 0, 0, 0, 11), W, "a party larger than the lodge");
        }

        private static void Lu4Links()
        {
            const string W = "lunch/LU-4";
            var lodges = new List<LunchLodgeIn>
            {
                new LunchLodgeIn(new float3(0, 100, 0), 1, true, 1),      // 0: near both stations of area 1
                new LunchLodgeIn(new float3(0, 130, 150), 1, true, 2),    // 1: 30 m above station 0 (out), 25 m above station 1 (in)
                new LunchLodgeIn(new float3(0, 40, 199), 1, true, 3),     // 2: far below station 0: in (no climb limit down)
                new LunchLodgeIn(new float3(0, 100, 10), 1, false, 4),    // 3: depot / merged / unknown tier
                new LunchLodgeIn(new float3(0, 100, 10), -1, true, 5),    // 4: unknown area
                new LunchLodgeIn(new float3(0, 100, 10), 2, true, 6),     // 5: another area
                new LunchLodgeIn(new float3(0, 100, 201), 1, true, 7),    // 6: 201 m from station 0, at station 1
            };
            var stations = new List<LunchStationIn>
            {
                new LunchStationIn(new float3(0, 100, 0), 1),             // 0: a base
                new LunchStationIn(new float3(0, 105, 201), 1),           // 1: a top of the same area
                new LunchStationIn(new float3(0, 100, 0), -1),            // 2: unknown area
            };
            var links = new List<LunchLink> { new LunchLink(9, 9, 9f) };
            SkiLunchRules.Links(lodges, stations, links);
            bool Has(int l, int s) { foreach (LunchLink k in links) if (k.Lodge == l && k.Station == s) return true; return false; }
            s_Check(Has(0, 0), W, "lodge 0 at station 0");
            s_Check(!Has(0, 1), W, "lodge 0 is 201 m from station 1: out");
            s_Check(!Has(1, 0), W, "30 m above: out");
            s_Check(Has(1, 1), W, "exactly 25 m above station 1 at 51 m: in");
            s_Check(Has(2, 0) && Has(2, 1), W, "below: in, several stations");
            s_Check(!Has(3, 0) && !Has(4, 0) && !Has(5, 0), W, "ineligible, unknown area, other area: out");
            s_Check(!Has(6, 0) && Has(6, 1), W, "201 m out, 0 m in");
            foreach (LunchLink k in links)
                s_Check(k.Station != 2, W, "a station of an unknown area linked");
            s_Check(links.Count == 5, W, "links " + links.Count + " (stale entries not cleared?)");
            // one base area: farther than LinkM, up to BaseLinkM, with the same climb limit; another base or none keeps LinkM
            var far = new List<LunchLodgeIn>
            {
                new LunchLodgeIn(new float3(SkiLunchRules.BaseLinkM, 125, 0), 1, true, 1, 7), new LunchLodgeIn(new float3(SkiLunchRules.BaseLinkM + 1f, 100, 0), 1, true, 2, 7),
                new LunchLodgeIn(new float3(210, 126, 0), 1, true, 3, 7), new LunchLodgeIn(new float3(210, 100, 0), 1, true, 4, 8),
                new LunchLodgeIn(new float3(210, 100, 0), 1, true, 5), new LunchLodgeIn(new float3(200, 100, 0), 1, true, 6),
            };
            SkiLunchRules.Links(far, new List<LunchStationIn> { new LunchStationIn(new float3(0, 100, 0), 1, 7) }, links);
            s_Check(links.Count == 2 && links[0].Lodge == 0 && links[1].Lodge == 5, W, "same base: 350 m in, 351 m and 26 m of climb out; another base and no base: 210 m out");
            SkiLunchRules.Links(far, new List<LunchStationIn> { new LunchStationIn(new float3(0, 100, 0), 1) }, links);
            s_Check(links.Count == 1 && links[0].Lodge == 5, W, "a station in no base links by LinkM alone");
            s_Check(SkiLunchRules.BaseLinkM >= SkiLunchRules.LinkM && SkiLunchRules.BaseLinkM + 50f <= 2f * SkiLunchRules.LinkM, W, "the way back stays a walk (2 x LinkM to the load point)");
            // the climb limit is inclusive: exactly ClimbM above links
            var edge = new List<LunchLodgeIn> { new LunchLodgeIn(new float3(0, 125, 0), 1, true, 1), new LunchLodgeIn(new float3(0, 125.5f, 0), 1, true, 2),
                                                new LunchLodgeIn(new float3(200, 100, 0), 1, true, 3) };
            SkiLunchRules.Links(edge, new List<LunchStationIn> { new LunchStationIn(new float3(0, 100, 0), 1) }, links);
            s_Check(links.Count == 2 && links[0].Lodge == 0 && links[1].Lodge == 2, W, "25 m above in, 25.5 out, exactly 200 m in");
        }

        private static void Lu5Stays()
        {
            const string W = "lunch/LU-5";
            int lo = int.MaxValue, hi = int.MinValue;
            for (int i = 0; i < 5000; i++)
            {
                int m = SkiLunchRules.StayMinutes(i, 1, 7);
                lo = math.min(lo, m);
                hi = math.max(hi, m);
            }
            s_Check(lo == SkiLunchRules.StayMinMinutes && hi == SkiLunchRules.StayMaxMinutes, W, "stays " + lo + "-" + hi);
            s_Check(lo == 45 && hi == 75 && SkiLunchRules.StayFrames(45) == 8192u && SkiLunchRules.StayFrames(75) == 13653u, W, "stay frames " + SkiLunchRules.StayFrames(45) +
                    " / " + SkiLunchRules.StayFrames(75));
            // a party draws by its key (version -1): every member gets the same stay
            int partyKey = 123456;
            int s0 = SkiLunchRules.StayMinutes(partyKey, -1, 7);
            for (int k = 0; k < 4; k++)
                s_Check(SkiLunchRules.StayMinutes(partyKey, -1, 7) == s0, W, "party stay differs");
            // end frames across the wrap
            uint seat = uint.MaxValue - 100u, end = unchecked(seat + SkiLunchRules.StayFrames(30));
            s_Check(!SkiLunchRules.AtOrAfter(unchecked(end - 1u), end) && SkiLunchRules.AtOrAfter(end, end) &&
                    SkiLunchRules.AtOrAfter(unchecked(end + 5u), end), W, "AtOrAfter across the wrap");
            s_Check(SkiLunchRules.WalkFrames(0f) == 0u && SkiLunchRules.WalkFrames(float.NaN) == 0u && SkiLunchRules.WalkFrames(-5f) == 0u, W, "no walk");
            s_Check(SkiLunchRules.WalkFrames(SkiLunchRules.LinkM) == (uint)math.ceil(SkiLunchRules.LinkM / SkiLunchRules.WalkMps * 60f), W,
                    "200 m walk " + SkiLunchRules.WalkFrames(SkiLunchRules.LinkM));
        }

        private static void Lu6EndRoute()
        {
            const string W = "lunch/LU-6";
            s_Check(SkiLunchRules.EndRoute(true, true, true, false, true) == LunchEndRoute.SkiOff, W, "top -> ski off");
            s_Check(SkiLunchRules.EndRoute(true, false, true, false, true) == LunchEndRoute.BaseLine, W, "base -> that line");
            s_Check(SkiLunchRules.EndRoute(true, true, false, false, true) == LunchEndRoute.OtherLine, W, "top gone -> another lift");
            s_Check(SkiLunchRules.EndRoute(true, false, false, false, true) == LunchEndRoute.OtherLine, W, "base closed -> another lift");
            s_Check(SkiLunchRules.EndRoute(true, false, false, false, false) == LunchEndRoute.Home, W, "no lift -> home");
            s_Check(SkiLunchRules.EndRoute(true, true, true, true, true) == LunchEndRoute.Home, W, "past the deadline -> home");
            s_Check(SkiLunchRules.EndRoute(false, true, true, false, true) == LunchEndRoute.Release, W, "not a day rider -> release");
            float3 top = new float3(0, 50, 0);
            float3 p = SkiLunchRules.SkiOutPoint(top, new float3(100, 70, 0));
            s_Check(math.abs(p.x - SkiLunchRules.SkiOutM) < 1e-3f && p.y == 50f && math.abs(p.z) < 1e-3f, W, "ski-out 15 m toward the lodge " + p);
            float3 q = SkiLunchRules.SkiOutPoint(top, new float3(5, 70, 5));
            s_Check(q.x == 5f && q.z == 5f && q.y == 50f, W, "a lodge nearer than 15 m: its point " + q);
        }

        private static void Lu7Memo()
        {
            const string W = "lunch/LU-7";
            s_Check(SkiLunchRules.MemoFrames == SkiPartyRules.CacheFrames, W, "memo window " + SkiLunchRules.MemoFrames + " vs CacheFrames");
            foreach (uint at in new[] { 500u, uint.MaxValue - 1000u })
            {
                s_Check(SkiLunchRules.MemoHolds(at, at), W, "holds at once");
                s_Check(SkiLunchRules.MemoHolds(at, unchecked(at + SkiLunchRules.MemoFrames - 1u)), W, "holds to the last frame");
                s_Check(!SkiLunchRules.MemoHolds(at, unchecked(at + SkiLunchRules.MemoFrames)), W, "ends at MemoFrames");
                s_Check(!SkiLunchRules.MemoHolds(at, unchecked(at - 1u)), W, "a stamp in the future");
                uint end = unchecked(at + 6000u);
                s_Check(SkiLunchRules.JoinMemo(unchecked(end - SkiLunchRules.MinJoinFrames), end), W, "joins with MinJoinFrames left");
                s_Check(!SkiLunchRules.JoinMemo(unchecked(end - SkiLunchRules.MinJoinFrames + 1u), end), W, "too late to join");
            }
        }

        private static void Lu8Off()
        {
            const string W = "lunch/LU-8";
            uint now = 100000u, end = now + 5000u, seated = now - 1000u;
            foreach (bool failed in new[] { false, true })
            {
                s_Check(!SkiLunchRules.MayDecide(false, failed), W, "off decides");
                s_Check(!SkiLunchRules.KeepMemo(false, failed), W, "off keeps a memo");
                s_Check(SkiLunchRules.MustEnd(false, failed, false, now, end, seated), W, "off: a lunch goes on");
            }
            s_Check(!SkiLunchRules.MayDecide(true, true) && !SkiLunchRules.KeepMemo(true, true) && SkiLunchRules.MustEnd(true, true, false, now, end, seated),
                    W, "failed: like off");
            s_Check(SkiLunchRules.MayDecide(true, false) && SkiLunchRules.KeepMemo(true, false), W, "on decides");
            s_Check(!SkiLunchRules.MustEnd(true, false, false, now, end, seated), W, "on: the lunch goes on before its end");
            s_Check(SkiLunchRules.MustEnd(true, false, false, end, end, seated), W, "on: ends at its end frame");
            s_Check(SkiLunchRules.MustEnd(true, false, true, now, end, seated), W, "adopted: ends at once");
            s_Check(SkiLunchRules.MustEnd(true, false, false, seated + SkiLunchRules.LunchMaxFrames, uint.MaxValue / 2u, seated), W, "watchdog");
            s_Check(!SkiLunchRules.MustEnd(true, false, false, seated + SkiLunchRules.LunchMaxFrames - 1u, uint.MaxValue / 2u, seated), W, "watchdog early");
            // the clock of a skier outside custody is the custody draw: a taker, from its hungry minute for its stay
            int at = 0, notTaker = 0;
            for (int i = 0; i < 2000; i++)
            {
                bool taker = SkiLunchRules.IsTaker(i, 1, 9, SkiLunchRules.ClockTakerPermille);   // r14: the clock keeps its own share
                int h = SkiLunchRules.HungryMinute(i, 1, 9), s = SkiLunchRules.StayMinutes(i, 1, 9);
                bool inside = SkiLunchRules.ClockAtLunch(i, 1, 9, h) && SkiLunchRules.ClockAtLunch(i, 1, 9, h + s - 1);
                bool outside = !SkiLunchRules.ClockAtLunch(i, 1, 9, h - 1) && !SkiLunchRules.ClockAtLunch(i, 1, 9, h + s);
                if (taker)
                {
                    s_Check(inside && outside, W, "clock window of " + i);
                    at++;
                }
                else
                {
                    s_Check(!SkiLunchRules.ClockAtLunch(i, 1, 9, h), W, "a non-taker at lunch " + i);
                    notTaker++;
                }
            }
            s_Check(at > 0 && notTaker > 0, W, "both kinds seen");
        }

        private static void Lu9PartySeats()
        {
            const string W = "lunch/LU-9";
            // the critique's case: a family of 5, 3 lunched today, 2 here: 2 seats (the old count reserved 5, 3 of them phantom)
            var fam = new List<LunchMemberIn>
            {
                new LunchMemberIn(true, false, false, true),
                new LunchMemberIn(true, false, false, true),
                new LunchMemberIn(true, true, false, true),
                new LunchMemberIn(true, true, false, false),
                new LunchMemberIn(true, true, false, false),
            };
            s_Check(SkiLunchRules.PartySeats(fam, out bool together) == 2 && together, W, "5 with 3 lunched: 2 seats, together");
            // one that needs lunch is a lap away: the party is not together (no decision), its seat is not counted
            fam[1] = new LunchMemberIn(true, false, false, false);
            s_Check(SkiLunchRules.PartySeats(fam, out together) == 1 && !together, W, "a member a lap away: not together");
            // going home and out of custody take no seat and do not split
            var home = new List<LunchMemberIn>
            {
                new LunchMemberIn(true, false, false, true),
                new LunchMemberIn(true, false, true, false),
                new LunchMemberIn(false, false, false, false),
                new LunchMemberIn(true, false, false, true),
            };
            s_Check(SkiLunchRules.PartySeats(home, out together) == 2 && together, W, "going home / out of custody: no seat, together");
            s_Check(SkiLunchRules.PartySeats(new List<LunchMemberIn>(), out together) == 1 && together, W, "empty: the decider alone");
            var all = new List<LunchMemberIn>();
            for (int i = 0; i < 6; i++)
                all.Add(new LunchMemberIn(true, false, false, true));
            s_Check(SkiLunchRules.PartySeats(all, out together) == 6 && together, W, "6 that can come: 6");
        }

        private static void Lu10JoinGuard()
        {
            const string W = "lunch/LU-10";
            uint end = 500000u, back = 900u, ride = 1200u;
            s_Check(SkiLunchRules.JoinGuard(end, back, ride, end + back + ride), W, "deadline exactly at the return");
            s_Check(SkiLunchRules.JoinGuard(end, back, ride, end + back + ride + 5000u), W, "deadline after");
            s_Check(!SkiLunchRules.JoinGuard(end, back, ride, end + back + ride - 1u), W, "deadline one frame early");
            s_Check(!SkiLunchRules.JoinGuard(end, back, ride, end), W, "deadline at the party's end");
            uint wrapEnd = uint.MaxValue - 1000u;
            s_Check(SkiLunchRules.JoinGuard(wrapEnd, back, ride, wrapEnd + back + ride + 10u), W, "wrap-safe after");
            s_Check(!SkiLunchRules.JoinGuard(wrapEnd, back, ride, wrapEnd + 10u), W, "wrap-safe early");
        }

        private static void Lu11PastDeadline()
        {
            const string W = "lunch/LU-11";
            uint now = 100000u, end = now + 5000u, seated = now - 1000u;
            s_Check(SkiLunchRules.MustEnd(true, false, false, now, end, seated, pastDeadline: true), W, "on: past its deadline ends at once");
            s_Check(!SkiLunchRules.MustEnd(true, false, false, now, end, seated, pastDeadline: false), W, "on: before its deadline goes on");
            s_Check(SkiLunchRules.MustEnd(false, false, false, now, end, seated, pastDeadline: true), W, "off: ends");
        }
    }
}
