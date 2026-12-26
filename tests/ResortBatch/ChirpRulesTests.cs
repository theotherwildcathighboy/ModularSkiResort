// Tests for the chirp rules (SkiChirpRules.cs / SkiChirpBook, 1.1 T321 = H-D of docs/research/1.1/DESIGN-HUB-LIFE.md section 3). Where-tags
// `chirps/CH-n`.
//   CH-1  the catalog: 20 kinds and 2 accounts with their SAVED prefab names (literal), locale ids, variant counts, accounts, events
//   CH-2  the buckets: KindOf for each event and fact; IsKid by CitizenAge; PowderDetail (NaN, the deep line)
//   CH-3  the ledger's events -> chirp events (PowerBack, TrailThin, TrailBack make none)
//   CH-4  the daily cap and the spacing: 3 a day, 2 in-game hours apart; the cap drops the rest of the queue; offers past the cap
//   CH-5  priority: NoPower first ... LocalUp last; the same event: the older first
//   CH-6  per-event limits: a lift once a day, two stops a day, PowerBack cancels; a record once per area and day; new lifts merge into
//         NewLifts; powder: the most powder wins, one a day, two a season; LocalUp once a day; opening day once per area and season
//   CH-7  age: a candidate older than its event's MaxWaitHours is dropped at the pick
//   CH-8  the roll: the queue and the day's counters go, the season memory stays; the first roll drops nothing
//   CH-9  opening day from the saved history (SeasonOpenState): whole day, this month, last month, gaps and unknown months, the season edge
//   CH-10 the record: the bar (1.1 x the best, the floor, the month minimum) and the crossing (seen in this session, whole day, no repeat)
//   CH-11 indexCounts from the keys (the chirp ids only, the highest index + 1)
//   CH-12 the queue bound: a full queue sheds its lowest priority
//   CH-13 r23/hub: slides and the all-clear: the ledger mapping (count, flag), Rank, one chirp per slide (the most serious fact wins
//         while queued), two slides a day, the all-clear once per area and day
//   CH-K  the constants (design 3.5) and the deep powder line against the ledger's powder mark
// Oracles are literal hand values.

using System.IO;
using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.SkiChirpRules;

namespace ResortBatch
{
    public static class ChirpRulesTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Catalog();
            Buckets();
            Events();
            CapAndSpacing();
            Priority();
            Limits();
            Age();
            Roll();
            SeasonOpen();
            Record();
            IndexCounts();
            QueueBound();
            SlidesAndAllClear();
            Constants();
        }

        private static void C(bool ok, string where, string msg) => s_Check(ok, where, msg);
        private static long H(double hours) => SkiResortDayRules.HoldFrames(hours);
        private static int K(int year, int month) => year * 12 + month - 1;   // SkiMoneyRules.MonthKey

        private static SkiChirpCandidate Cand(SkiChirpEvent e, long sign, long subject, long frame, int detail = 0, int season = 2026) =>
            new SkiChirpCandidate { Event = e, Sign = sign, Subject = subject, Frame = frame, Detail = detail, Season = season };

        private static SkiChirpBook Book(long dayStart = 1000000)
        {
            var b = new SkiChirpBook();
            b.Roll(dayStart);
            return b;
        }

        private static SkiMonthSkiDays M(int key, int skiDays, bool gap = false) => new SkiMonthSkiDays { Key = key, SkiDays = skiDays, Gap = gap };

        // CH-1
        private static void Catalog()
        {
            const string W = "chirps/CH-1 catalog";
            var names = new List<string>();
            foreach (SkiChirpKind k in R.Kinds)
                names.Add(R.PrefabName(k));
            C(string.Join(",", names) == "SkiChirpNoPowerRider,SkiChirpNoPowerPatrol,SkiChirpSeasonOpen,SkiChirpSeasonOpenGuns,SkiChirpRecordDay," +
                                         "SkiChirpPowderFresh,SkiChirpPowderDeep,SkiChirpNewLift,SkiChirpNewLifts,SkiChirpLocalUpKid,SkiChirpLocalUp," +
                                         "SkiChirpAvalancheHurt,SkiChirpAvalancheCutOff,SkiChirpAvalancheRoad,SkiChirpPatrolAllClear,SkiChirpPatrolSweepPartial," +
                                         "SkiChirpAvalancheLarge,SkiChirpAvalancheBuildings,SkiChirpAvalancheStreet,SkiChirpResortStar,SkiChirpSeasonGoals",
              W, "the 21 saved chirp prefab names, in order: " + string.Join(",", names));
            C(R.AccountPrefabName(SkiChirpAccount.Mountain) == "SkiChirpAccountMountain" && R.AccountPrefabName(SkiChirpAccount.Patrol) == "SkiChirpAccountPatrol",
              W, "the 2 saved account prefab names");
            C(R.Accounts.Length == 2, W, "two accounts");
            C(R.LocaleId(SkiChirpKind.PowderDeep) == "SkiResort.Chirp[PowderDeep]" && R.AccountLocaleId(SkiChirpAccount.Patrol) == "SkiResort.ChirpAccount[Patrol]",
              W, "locale ids");
            int three = 0, two = 0;
            foreach (SkiChirpKind k in R.Kinds)
            {
                if (R.Variants(k) == 3) three++;
                else if (R.Variants(k) == 2) two++;
            }
            C(three == 12 && two == 9, W, $"variants: 12 kinds with 3, 9 with 2 (got {three} / {two})");
            C(R.Variants(SkiChirpKind.NoPowerPatrol) == 2 && R.Variants(SkiChirpKind.SeasonOpenGuns) == 2 && R.Variants(SkiChirpKind.NewLifts) == 2 &&
              R.Variants(SkiChirpKind.AvalancheCutOff) == 2 && R.Variants(SkiChirpKind.AvalancheRoad) == 2 && R.Variants(SkiChirpKind.PatrolSweepPartial) == 2,
              W, "the two-variant kinds");
            C(R.AccountOf(SkiChirpKind.NoPowerRider) == SkiChirpAccount.None && R.AccountOf(SkiChirpKind.LocalUpKid) == SkiChirpAccount.None &&
              R.AccountOf(SkiChirpKind.LocalUp) == SkiChirpAccount.None, W, "citizen-sent kinds have no account");
            C(R.AccountOf(SkiChirpKind.NoPowerPatrol) == SkiChirpAccount.Patrol && R.AccountOf(SkiChirpKind.AvalancheHurt) == SkiChirpAccount.Patrol &&
              R.AccountOf(SkiChirpKind.PatrolAllClear) == SkiChirpAccount.Patrol && R.AccountOf(SkiChirpKind.PatrolSweepPartial) == SkiChirpAccount.Patrol, W, "Ski Patrol sends the stop without a rider, the injuries and the all-clear");
            int mountain = 0;
            foreach (SkiChirpKind k in R.Kinds)
                if (R.AccountOf(k) == SkiChirpAccount.Mountain)
                    mountain++;
            C(mountain == 13, W, $"Mountain Report sends 13 kinds (got {mountain})");
            var events = new HashSet<SkiChirpEvent>();
            foreach (SkiChirpKind k in R.Kinds)
                events.Add(R.EventOfKind(k));
            C(events.Count == 9 && !events.Contains(SkiChirpEvent.None), W, "the kinds cover the nine events");
            var unique = new HashSet<string>(names);
            C(unique.Count == 21, W, "names unique");
        }

        // CH-2
        private static void Buckets()
        {
            const string W = "chirps/CH-2 buckets";
            C(R.KindOf(SkiChirpEvent.NoPower, false, 0, true, false) == SkiChirpKind.NoPowerRider, W, "a rider: NoPowerRider");
            C(R.KindOf(SkiChirpEvent.NoPower, false, 0, false, false) == SkiChirpKind.NoPowerPatrol, W, "no rider: Ski Patrol");
            C(R.KindOf(SkiChirpEvent.SeasonOpen, false, 0, false, false) == SkiChirpKind.SeasonOpen, W, "natural snow opening");
            C(R.KindOf(SkiChirpEvent.SeasonOpen, false, 1, false, false) == SkiChirpKind.SeasonOpenGuns, W, "made snow only");
            C(R.KindOf(SkiChirpEvent.Record, false, 0, false, false) == SkiChirpKind.RecordDay, W, "record");
            C(R.KindOf(SkiChirpEvent.Powder, false, 500, false, false) == SkiChirpKind.PowderFresh, W, "0.5 powder: fresh");
            C(R.KindOf(SkiChirpEvent.Powder, false, 999, false, false) == SkiChirpKind.PowderFresh, W, "0.999 powder: fresh");
            C(R.KindOf(SkiChirpEvent.Powder, false, 1000, false, false) == SkiChirpKind.PowderDeep, W, "full powder: deep");
            C(R.KindOf(SkiChirpEvent.NewLift, false, 0, false, false) == SkiChirpKind.NewLift, W, "one new lift");
            C(R.KindOf(SkiChirpEvent.NewLift, true, 0, false, false) == SkiChirpKind.NewLifts, W, "merged: new lifts");
            C(R.KindOf(SkiChirpEvent.LocalUp, false, 0, false, true) == SkiChirpKind.LocalUpKid, W, "a kid with a household adult");
            C(R.KindOf(SkiChirpEvent.LocalUp, false, 0, false, false) == SkiChirpKind.LocalUp, W, "an adult (or a kid alone): self");
            C(R.IsKid(0) && R.IsKid(1) && !R.IsKid(2) && !R.IsKid(3) && !R.IsKid(-1), W, "child and teen are kids; adult, elderly and junk are not");
            C(R.PowderDetail(double.NaN) == 0 && R.PowderDetail(-1) == 0 && R.PowderDetail(0.5) == 500 && R.PowderDetail(1.0) == 1000 &&
              R.PowderDetail(0.9996) == 1000 && R.PowderDetail(50) == 10000, W, "PowderDetail");
        }

        // CH-3
        private static void Events()
        {
            const string W = "chirps/CH-3 events";
            C(R.EventOf(SkiDayEventKind.NoPower) == SkiChirpEvent.NoPower && R.EventOf(SkiDayEventKind.SeasonOpen) == SkiChirpEvent.SeasonOpen &&
              R.EventOf(SkiDayEventKind.Record) == SkiChirpEvent.Record && R.EventOf(SkiDayEventKind.Powder) == SkiChirpEvent.Powder &&
              R.EventOf(SkiDayEventKind.NewLift) == SkiChirpEvent.NewLift && R.EventOf(SkiDayEventKind.LocalUp) == SkiChirpEvent.LocalUp,
              W, "the six ledger events map one to one");
            C(R.EventOf(SkiDayEventKind.PowerBack) == SkiChirpEvent.None && R.EventOf(SkiDayEventKind.TrailThin) == SkiChirpEvent.None &&
              R.EventOf(SkiDayEventKind.TrailBack) == SkiChirpEvent.None && R.EventOf(SkiDayEventKind.None) == SkiChirpEvent.None,
              W, "the rest make no chirp");
        }

        // CH-4
        private static void CapAndSpacing()
        {
            const string W = "chirps/CH-4 cap and spacing";
            long t = 1000000 + H(3.0);   // 08:00
            SkiChirpBook b = Book();
            C(b.Offer(Cand(SkiChirpEvent.NewLift, 1, 11, t)) == SkiChirpOffer.Queued, W, "new lift queued");
            C(b.Offer(Cand(SkiChirpEvent.Record, 2, 2, t)) == SkiChirpOffer.Queued, W, "record queued");
            C(b.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, t)) == SkiChirpOffer.Queued, W, "local up queued");
            C(b.Offer(Cand(SkiChirpEvent.Powder, 1, 1, t, 600)) == SkiChirpOffer.Queued, W, "powder queued");
            C(b.TryPick(t, out SkiChirpCandidate c) && c.Event == SkiChirpEvent.Record, W, "the first pick: Record (highest priority queued)");
            b.Commit(c, SkiChirpKind.RecordDay, t);
            C(!b.TryPick(t + H(1.0), out _), W, "one hour later: spacing holds");
            C(!b.TryPick(t + H(2.0) - 1, out _), W, "a frame short of two hours: still held");
            C(b.TryPick(t + H(2.0), out c) && c.Event == SkiChirpEvent.Powder, W, "two hours later: Powder");
            b.Commit(c, SkiChirpKind.PowderFresh, t + H(2.0));
            C(b.TryPick(t + H(4.0), out c) && c.Event == SkiChirpEvent.NewLift, W, "four hours: NewLift");
            b.Commit(c, SkiChirpKind.NewLift, t + H(4.0));
            C(b.SentToday == 3 && b.Queue.Count == 0 && b.DroppedCap == 1, W, $"the cap: 3 sent, the LocalUp dropped by the cap (sent {b.SentToday}, queue {b.Queue.Count}, cap {b.DroppedCap})");
            C(!b.TryPick(t + H(9.0), out _), W, "nothing after the cap");
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 77, t + H(9.0))) == SkiChirpOffer.Limit && b.DroppedCap == 2, W, "an offer past the cap: Limit");
            C(b.SentKinds.Count == 3 && b.SentKinds[0] == SkiChirpKind.RecordDay, W, "the sent kinds are kept for the day line");
            var fresh = Book();
            C(fresh.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, t)) == SkiChirpOffer.Queued && fresh.TryPick(t, out _), W,
              "the first chirp of a load needs no spacing");
        }

        // CH-5
        private static void Priority()
        {
            const string W = "chirps/CH-5 priority";
            long t = 2000000;
            SkiChirpBook b = Book(t - H(3.0));
            b.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, t));
            b.Offer(Cand(SkiChirpEvent.NewLift, 1, 11, t + 1));
            b.Offer(Cand(SkiChirpEvent.NewLift, 2, 21, t));
            b.Offer(Cand(SkiChirpEvent.NoPower, 1, 11, t + 5));
            C(b.TryPick(t + 10, out SkiChirpCandidate c) && c.Event == SkiChirpEvent.NoPower, W, "NoPower beats everything");
            b.Commit(c, SkiChirpKind.NoPowerPatrol, t + 10);
            C(b.TryPick(t + 10 + H(2.0), out c) && c.Event == SkiChirpEvent.NewLift && c.Sign == 2, W, "same event: the older (area 2, offered first)");
            b.Commit(c, SkiChirpKind.NewLift, t + 10 + H(2.0));
            C(b.TryPick(t + 10 + H(4.0), out c) && c.Event == SkiChirpEvent.NewLift && c.Sign == 1, W, "then the other new lift");
            C(SkiChirpEvent.NoPower < SkiChirpEvent.SeasonOpen && SkiChirpEvent.SeasonOpen < SkiChirpEvent.Record &&
              SkiChirpEvent.Record < SkiChirpEvent.Powder && SkiChirpEvent.Powder < SkiChirpEvent.NewLift && SkiChirpEvent.NewLift < SkiChirpEvent.LocalUp,
              W, "the design's order");
        }

        // CH-6
        private static void Limits()
        {
            const string W = "chirps/CH-6 limits";
            long t = 3000000;
            SkiChirpBook b = Book(t - H(3.0));
            // power stops
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 11, t)) == SkiChirpOffer.Queued, W, "stop at lift 11");
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 11, t + 1)) == SkiChirpOffer.Duplicate, W, "lift 11 again: duplicate");
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 12, t)) == SkiChirpOffer.Queued, W, "stop at lift 12");
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 2, 21, t)) == SkiChirpOffer.Limit, W, "a third stop the same day: limit (two a day)");
            C(b.Cancel(SkiChirpEvent.NoPower, 12) == SkiChirpOffer.Cancelled && b.Queue.Count == 1, W, "PowerBack cancels the queued stop at 12");
            C(b.Cancel(SkiChirpEvent.NoPower, 99) == SkiChirpOffer.Ignored, W, "nothing queued: ignored");
            C(b.TryPick(t, out SkiChirpCandidate c) && c.Subject == 11, W, "the stop at 11 goes");
            b.Commit(c, SkiChirpKind.NoPowerRider, t);
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 11, t + H(5.0))) == SkiChirpOffer.Duplicate, W, "lift 11 a second time that day: duplicate");
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 13, t + H(5.0))) == SkiChirpOffer.Queued, W, "a second lift: still allowed (one sent, none queued)");
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 14, t + H(5.0))) == SkiChirpOffer.Limit, W, "one sent plus one queued: limit");

            // records, new lifts, local up
            b = Book(t - H(3.0));
            C(b.Offer(Cand(SkiChirpEvent.Record, 1, 1, t)) == SkiChirpOffer.Queued, W, "record at area 1");
            C(b.Offer(Cand(SkiChirpEvent.Record, 1, 1, t)) == SkiChirpOffer.Duplicate, W, "record at area 1 again: duplicate");
            C(b.Offer(Cand(SkiChirpEvent.Record, 2, 2, t)) == SkiChirpOffer.Queued, W, "record at area 2: its own");
            C(b.Offer(Cand(SkiChirpEvent.NewLift, 1, 11, t)) == SkiChirpOffer.Queued, W, "new lift 11 at area 1");
            C(b.Offer(Cand(SkiChirpEvent.NewLift, 1, 11, t)) == SkiChirpOffer.Duplicate, W, "the same lift again: duplicate");
            C(b.Offer(Cand(SkiChirpEvent.NewLift, 1, 12, t)) == SkiChirpOffer.Merged, W, "a second new lift at area 1: merged");
            SkiChirpCandidate merged = b.Queue.Find(q => q.Event == SkiChirpEvent.NewLift);
            C(merged.Merged && merged.Subject == 1 && R.KindOf(merged.Event, merged.Merged, 0, false, false) == SkiChirpKind.NewLifts, W,
              "the merged candidate links the area and sends NewLifts");
            C(b.Offer(Cand(SkiChirpEvent.NewLift, 1, 13, t)) == SkiChirpOffer.Duplicate, W, "a third new lift: one chirp only");
            C(b.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, t)) == SkiChirpOffer.Queued, W, "local up");
            C(b.Offer(Cand(SkiChirpEvent.LocalUp, 2, 51, t)) == SkiChirpOffer.Duplicate, W, "a second local up the same day: city-wide once");

            // powder
            b = Book(t - H(3.0));
            C(b.Offer(Cand(SkiChirpEvent.Powder, 1, 1, t, 600)) == SkiChirpOffer.Queued, W, "powder 0.6 at area 1");
            C(b.Offer(Cand(SkiChirpEvent.Powder, 2, 2, t, 900)) == SkiChirpOffer.Replaced && b.Queue[0].Sign == 2 && b.Queue[0].Detail == 900,
              W, "more powder at area 2: the chirp moves there");
            C(b.Offer(Cand(SkiChirpEvent.Powder, 3, 3, t, 700)) == SkiChirpOffer.Duplicate, W, "less powder: dropped");
            C(b.TryPick(t, out c) && c.Sign == 2, W, "area 2 goes");
            b.Commit(c, SkiChirpKind.PowderFresh, t);
            C(b.Offer(Cand(SkiChirpEvent.Powder, 1, 1, t + H(3.0), 1000)) == SkiChirpOffer.Duplicate, W, "one powder chirp a day");
            b.Roll(t - H(3.0) + SkiResortDayRules.DayFrames);
            long t2 = t + SkiResortDayRules.DayFrames;
            C(b.Offer(Cand(SkiChirpEvent.Powder, 1, 1, t2, 800)) == SkiChirpOffer.Queued && b.TryPick(t2, out c), W, "the next day: powder again");
            b.Commit(c, SkiChirpKind.PowderFresh, t2);
            b.Roll(t - H(3.0) + 2L * SkiResortDayRules.DayFrames);
            long t3 = t + 2L * SkiResortDayRules.DayFrames;
            C(b.Offer(Cand(SkiChirpEvent.Powder, 1, 1, t3, 800)) == SkiChirpOffer.Limit, W, "a third powder day in the season: limit");
            C(b.Offer(Cand(SkiChirpEvent.Powder, 1, 1, t3, 800, 2027)) == SkiChirpOffer.Queued, W, "the next season: allowed again");

            // opening day
            b = Book(t - H(3.0));
            C(b.Offer(Cand(SkiChirpEvent.SeasonOpen, 1, 1, t)) == SkiChirpOffer.Queued, W, "opening day at area 1");
            C(b.Offer(Cand(SkiChirpEvent.SeasonOpen, 1, 1, t)) == SkiChirpOffer.Duplicate, W, "queued twice: duplicate");
            C(b.TryPick(t, out c), W, "it goes");
            b.Commit(c, SkiChirpKind.SeasonOpen, t);
            b.Roll(t - H(3.0) + SkiResortDayRules.DayFrames);
            C(b.Offer(Cand(SkiChirpEvent.SeasonOpen, 1, 1, t + SkiResortDayRules.DayFrames)) == SkiChirpOffer.Duplicate, W,
              "the same area and season the next day: duplicate (memory)");
            C(b.Offer(Cand(SkiChirpEvent.SeasonOpen, 1, 1, t + SkiResortDayRules.DayFrames, 0, 2027)) == SkiChirpOffer.Queued, W, "the next season: allowed");
        }

        // CH-7
        private static void Age()
        {
            const string W = "chirps/CH-7 age";
            long t = 4000000;
            SkiChirpBook b = Book(t - H(3.0));
            b.Offer(Cand(SkiChirpEvent.NoPower, 1, 11, t));
            b.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, t));
            C(!b.TryPick(t + H(3.0) + 1, out SkiChirpCandidate c) || c.Event == SkiChirpEvent.LocalUp, W, "past 3 h the stop is dropped, the local up remains");
            C(b.DroppedExpired == 1, W, $"one expired (got {b.DroppedExpired})");
            b = Book(t - H(3.0));
            b.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, t));
            C(b.TryPick(t + H(8.0), out _), W, "at exactly 8 h the local up still goes");
            b = Book(t - H(3.0));
            b.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, t));
            C(!b.TryPick(t + H(8.0) + 1, out _) && b.DroppedExpired == 1, W, "past 8 h it is dropped");
            C(R.MaxWaitHours(SkiChirpEvent.NoPower) == 3.0 && R.MaxWaitHours(SkiChirpEvent.Powder) == 4.0 && R.MaxWaitHours(SkiChirpEvent.Record) == 6.0 &&
              R.MaxWaitHours(SkiChirpEvent.NewLift) == 6.0 && R.MaxWaitHours(SkiChirpEvent.SeasonOpen) == 8.0 && R.MaxWaitHours(SkiChirpEvent.LocalUp) == 8.0,
              W, "the wait table");
        }

        // CH-8
        private static void Roll()
        {
            const string W = "chirps/CH-8 roll";
            var b = new SkiChirpBook();
            C(b.Roll(100) == 0 && b.DayStart == 100, W, "the first roll drops nothing");
            b.Offer(Cand(SkiChirpEvent.Record, 1, 1, 200));
            b.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, 200));
            C(b.TryPick(200, out SkiChirpCandidate c), W, "pick");
            b.Commit(c, SkiChirpKind.RecordDay, 200);
            C(b.Roll(100) == 0 && b.SentToday == 1, W, "the same day start: no roll");
            C(b.Roll(100 + SkiResortDayRules.DayFrames) == 1 && b.Queue.Count == 0, W, "a roll drops the queued local up");
            C(b.SentToday == 0 && b.SentKinds.Count == 0 && b.DroppedCap == 0, W, "the day's counters start at 0");
            C(b.LastSentFrame == 200, W, "the spacing spans the roll (the last send is kept)");
            C(b.Offer(Cand(SkiChirpEvent.Record, 1, 1, 300)) == SkiChirpOffer.Queued, W, "a record again the next day");
            b.Reset();
            C(b.DayStart == long.MinValue && b.LastSentFrame == long.MinValue && b.Queue.Count == 0, W, "Reset (a load) clears all");
        }

        // CH-9
        private static void SeasonOpen()
        {
            const string W = "chirps/CH-9 opening day";
            int dec = K(2026, 12), nov = K(2026, 11), oct = K(2026, 10), mar = K(2026, 3), jul = K(2027, 7), jun = K(2027, 6);
            var none = new List<SkiMonthSkiDays>();
            C(R.SeasonOpenState(none, dec, 0, -1, 7, true) == SkiSeasonOpenState.NotYet, W, "a new city, nothing yet: NotYet");
            C(R.SeasonOpenState(none, dec, 0, -1, 7, false) == SkiSeasonOpenState.Unknown, W, "a partial ledger day: Unknown");
            C(R.SeasonOpenState(none, dec, -1, -1, 7, true) == SkiSeasonOpenState.Unknown, W, "this month unknown: Unknown");
            C(R.SeasonOpenState(none, dec, 3, -1, 7, true) == SkiSeasonOpenState.Opened, W, "ski days this month: Opened");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(nov, 40) }, dec, 0, -1, 7, true) == SkiSeasonOpenState.Opened, W, "November had ski days: Opened");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(mar, 100), M(nov, 0) }, dec, 0, -1, 7, true) == SkiSeasonOpenState.NotYet, W,
              "last season's March does not count: NotYet");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(oct, 0) }, dec, 0, -1, 7, true) == SkiSeasonOpenState.Unknown, W,
              "November missing while October is stored and last month unknown: Unknown (its sample may be pending)");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(oct, 0) }, dec, 0, 0, 7, true) == SkiSeasonOpenState.NotYet, W,
              "the same with last month known (0): NotYet");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(oct, 0) }, dec, 0, 5, 7, true) == SkiSeasonOpenState.Opened, W, "last month had ski days: Opened");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(nov, -1) }, dec, 0, -1, 7, true) == SkiSeasonOpenState.Unknown, W, "an unknown month this season: Unknown");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(nov, 0, true) }, dec, 0, -1, 7, true) == SkiSeasonOpenState.Unknown, W, "a gap this season: Unknown");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(nov, -1), M(oct, 9) }, dec, 0, -1, 7, true) == SkiSeasonOpenState.Opened, W,
              "a known ski day wins over an unknown month");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(jun, 30) }, jul, 0, 30, 7, true) == SkiSeasonOpenState.NotYet, W,
              "July starts a season: June's ski days are last season's");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(dec, 50) }, K(2027, 1), 0, 50, 1, true) == SkiSeasonOpenState.NotYet, W,
              "a season that starts in January: December is last season");
            C(R.SeasonOpenState(new List<SkiMonthSkiDays> { M(K(2027, 1), 80) }, dec, 0, -1, 7, true) == SkiSeasonOpenState.NotYet, W,
              "a stored month after this one is ignored");
            C(R.SeasonOfKey(dec, 7) == 2026 && R.SeasonOfKey(K(2027, 1), 7) == 2026 && R.SeasonOfKey(jul, 7) == 2027 && R.SeasonOfKey(K(2027, 1), 1) == 2027,
              W, "season keys");
        }

        // CH-10
        private static void Record()
        {
            const string W = "chirps/CH-10 record";
            C(!R.RecordBar(new List<SkiMonthSkiDays> { M(1, 100), M(2, 80) }, out _), W, "two months with ski days: no record yet");
            C(R.RecordBar(new List<SkiMonthSkiDays> { M(1, 100), M(2, 80), M(3, 60) }, out int bar) && bar == 111, W, $"best 100: the bar is 111 (got {bar})");
            C(R.RecordBar(new List<SkiMonthSkiDays> { M(1, 40), M(2, 10), M(3, 5) }, out bar) && bar == 50, W, $"best 40: the floor 50 (got {bar})");
            C(R.RecordBar(new List<SkiMonthSkiDays> { M(1, 500), M(2, 0), M(3, -1), M(4, 900, true), M(5, 20), M(6, 30) }, out bar) && bar == 551, W,
              $"zero, unknown and gap months do not count: best 500, bar 551 (got {bar})");
            C(!R.RecordBar(new List<SkiMonthSkiDays> { M(1, 500), M(2, 0), M(3, -1), M(4, 900, true) }, out _), W, "one counted month only: no record");
            C(!R.RecordBar(null, out _), W, "no history");
            C(R.RecordCrossed(110, 111, 111, true), W, "110 -> 111 crosses 111");
            C(!R.RecordCrossed(111, 140, 111, true), W, "already over: no second crossing");
            C(!R.RecordCrossed(-1, 140, 111, true), W, "the first look of a load is a baseline");
            C(!R.RecordCrossed(100, 140, 111, false), W, "a partial ledger day: no record");
            C(!R.RecordCrossed(100, 110, 111, true), W, "under the bar");
        }

        // CH-11
        private static void IndexCounts()
        {
            const string W = "chirps/CH-11 indexCounts";
            var into = new Dictionary<string, int> { { "Other", 7 } };
            int n = R.IndexCounts(new[]
            {
                "SkiResort.Chirp[A]:0", "SkiResort.Chirp[A]:2", "SkiResort.Chirp[A]:1", "SkiResort.Chirp[B]:0", "SkiResort.ChirpAccount[Mountain]",
                "SkiResort.RUN_NAME:3", "SkiResort.Chirp[C]:x", "SkiResort.Chirp[D]:",
            }, into);
            C(n == 2 && into["SkiResort.Chirp[A]"] == 3 && into["SkiResort.Chirp[B]"] == 1, W, "A = 3, B = 1");
            C(!into.ContainsKey("SkiResort.ChirpAccount[Mountain]") && !into.ContainsKey("SkiResort.RUN_NAME") && !into.ContainsKey("SkiResort.Chirp[C]") &&
              !into.ContainsKey("SkiResort.Chirp[D]") && into["Other"] == 7, W, "non-chirp keys, bad indices and other counts are left alone");
        }

        // CH-12
        private static void QueueBound()
        {
            const string W = "chirps/CH-12 queue bound";
            var b = Book(0);
            for (int i = 0; i < R.QueueMax; i++)
                b.Offer(Cand(SkiChirpEvent.Record, 100 + i, 100 + i, 10 + i));
            C(b.Queue.Count == R.QueueMax, W, "full");
            C(b.Offer(Cand(SkiChirpEvent.LocalUp, 1, 50, 50)) == SkiChirpOffer.Limit && b.Queue.Count == R.QueueMax, W, "a lower priority newcomer is dropped");
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 11, 50)) == SkiChirpOffer.Queued && b.Queue.Count == R.QueueMax &&
              b.Queue.FindIndex(q => q.Sign == 100 + R.QueueMax - 1) < 0, W, "a higher priority one takes the place of the newest lowest");
        }

        // CH-13
        private static void SlidesAndAllClear()
        {
            const string W = "chirps/CH-13 slides and all-clear";
            // the ledger mapping: a slide with injuries, debris on a road (cut off or not); a sweep only when every patroller is home
            C(R.EventOf(SkiDayEventKind.Avalanche, 2, 0) == SkiChirpEvent.Slide && R.EventOf(SkiDayEventKind.Avalanche, 0, 1) == SkiChirpEvent.Slide && R.EventOf(SkiDayEventKind.Avalanche, 0, 0) == SkiChirpEvent.None,
              W, "a slide chirps only when it hurt skiers");
            C(R.EventOf(SkiDayEventKind.RoadDebris, 1, 0) == SkiChirpEvent.Slide && R.EventOf(SkiDayEventKind.RoadDebris, 3, 1) == SkiChirpEvent.Slide,
              W, "road debris chirps (one street or more, cut off or not)");
            C(R.EventOf(SkiDayEventKind.RoadClear, 1, 0) == SkiChirpEvent.None, W, "a cleared road makes no chirp");
            C(R.EventOf(SkiDayEventKind.PatrolSweep, 4, 1) == SkiChirpEvent.AllClear && R.EventOf(SkiDayEventKind.PatrolSweep, 4, 0) == SkiChirpEvent.None,
              W, "the sweep chirps only with a flag (r57: the flag is the final count, SweepFlag)");
            C(R.EventOf(SkiDayEventKind.NoPower, 0, 0) == SkiChirpEvent.NoPower && R.EventOf(SkiDayEventKind.AvalancheControl, 3, 0) == SkiChirpEvent.None,
              W, "the older kinds map as before");
            C(R.SlideDetailOf(SkiDayEventKind.Avalanche, 1, 0) == R.SlideHurt && R.SlideDetailOf(SkiDayEventKind.Avalanche, 2, 1) == R.SlideHurt &&
              R.SlideDetailOf(SkiDayEventKind.Avalanche, 0, 1) == R.SlideLarge && R.SlideDetailOf(SkiDayEventKind.RoadDebris, 2, 1) == R.SlideCutOff &&
              R.SlideDetailOf(SkiDayEventKind.RoadDebris, 2, 0) == R.SlideRoad && R.SlideDetailOf(SkiDayEventKind.PatrolSweep, 4, 1) == 0,
              W, "the slide detail: hurt > cut off > road");
            C(R.KindOf(SkiChirpEvent.Slide, false, R.SlideHurt, false, false) == SkiChirpKind.AvalancheHurt &&
              R.KindOf(SkiChirpEvent.Slide, false, R.SlideCutOff, false, false) == SkiChirpKind.AvalancheCutOff &&
              R.KindOf(SkiChirpEvent.Slide, false, R.SlideLarge, false, false) == SkiChirpKind.AvalancheLarge &&
              R.KindOf(SkiChirpEvent.Slide, false, R.SlideRoad, false, false) == SkiChirpKind.AvalancheRoad &&
              R.KindOf(SkiChirpEvent.Slide, false, R.SlideStreet, false, false) == SkiChirpKind.AvalancheStreet &&
              R.KindOf(SkiChirpEvent.Slide, false, R.SlideBuildings, false, false) == SkiChirpKind.AvalancheBuildings &&
              R.KindOf(SkiChirpEvent.AllClear, false, 0, false, false) == SkiChirpKind.PatrolAllClear, W, "the kinds by detail");
            // r42: "All clear" only when every open trail was swept (4 of 6 swept: the partial sweep chirp, which states the fact). r57 (r56
            // night A: 5 of 6 swept, one patroller still out at the hard end, no chirp at all): the final count alone decides
            C(R.SweepFlag(6, 6) == R.SweepAll && R.SweepFlag(4, 6) == R.SweepPartial && R.SweepFlag(5, 6) == R.SweepPartial && R.SweepFlag(0, 6) == 0 &&
              R.SweepFlag(0, 0) == 0, W, "the sweep flag from the final count: all swept, partly swept (r56 nights A and C), nothing swept");
            C(R.KindOf(R.EventOf(SkiDayEventKind.PatrolSweep, 5, R.SweepFlag(5, 6)), false, R.SweepFlag(5, 6) == R.SweepPartial ? R.AllClearPartial : 0, false, false) ==
              SkiChirpKind.PatrolSweepPartial, W, "r57: night A (5 of 6, one still out at the hard end) sends the partial sweep chirp");
            C(R.EventOf(SkiDayEventKind.PatrolSweep, 4, R.SweepPartial) == SkiChirpEvent.AllClear &&
              R.KindOf(SkiChirpEvent.AllClear, false, R.AllClearPartial, false, false) == SkiChirpKind.PatrolSweepPartial &&
              R.KindOf(SkiChirpEvent.AllClear, false, 0, false, false) == SkiChirpKind.PatrolAllClear,
              W, "a partly swept evening gets the partial chirp, not the all clear");
            C(R.EventOfKind(SkiChirpKind.PatrolSweepPartial) == SkiChirpEvent.AllClear, W, "the partial chirp shares the once-a-day event");
            string localeText = File.ReadAllText(Path.Combine("mod/SkiResortMod", "LocaleEN.Chirps.cs"));
            int at = localeText.IndexOf("Chirp[PatrolSweepPartial]:0", StringComparison.Ordinal);
            C(at > 0 && !localeText.Substring(at, 600).ToLowerInvariant().Contains("all clear"), W, "the partial sweep text never says all clear");
            C(R.Rank(SkiChirpEvent.Slide) < R.Rank(SkiChirpEvent.NoPower) && R.Rank(SkiChirpEvent.LocalUp) < R.Rank(SkiChirpEvent.AllClear) &&
              R.Rank(SkiChirpEvent.NoPower) < R.Rank(SkiChirpEvent.LocalUp) && R.Rank(SkiChirpEvent.Star) > R.Rank(SkiChirpEvent.Slide) &&
              R.Rank(SkiChirpEvent.Star) < R.Rank(SkiChirpEvent.NoPower), W, "Rank: Slide first, then Star, AllClear last, the rest by value");
            {
                SkiChirpBook s = Book(0L);
                C(s.Offer(Cand(SkiChirpEvent.Star, 1, 1, 0L)) == SkiChirpOffer.Queued && s.Offer(Cand(SkiChirpEvent.Star, 1, 1, 5L)) == SkiChirpOffer.Duplicate &&
                  s.Offer(Cand(SkiChirpEvent.Star, 2, 2, 5L)) == SkiChirpOffer.Queued, W, "Star: one per area while queued, another area has its own");
                C(s.TryPick(10L, out SkiChirpCandidate star) && star.Sign == 1L, W, "the older star first");
                s.Commit(star, R.KindOf(SkiChirpEvent.Star, false, 4, false, false), 10L);
                C(s.SentKinds[0] == SkiChirpKind.ResortStar && s.Offer(Cand(SkiChirpEvent.Star, 1, 1, 20L)) == SkiChirpOffer.Duplicate, W,
                  "a star said today is not said again today");
                C(R.KindOf(SkiChirpEvent.Star, false, R.GoalsDetail, false, false) == SkiChirpKind.SeasonGoals && R.EventOfKind(SkiChirpKind.SeasonGoals) == SkiChirpEvent.Star, W,
                  "the season goals share the star's place");
            }

            // one chirp per slide (Subject = the slide's trail): the first fact queues, a more serious one replaces it, a lesser one is a duplicate
            long t = 2000000;
            var b = Book();
            C(b.Offer(Cand(SkiChirpEvent.Slide, 1, 203, t, R.SlideRoad)) == SkiChirpOffer.Queued, W, "road debris queued");
            C(b.Offer(Cand(SkiChirpEvent.Slide, 1, 203, t + 1, R.SlideHurt)) == SkiChirpOffer.Replaced && b.Queue.Count == 1 && b.Queue[0].Detail == R.SlideHurt,
              W, "the injuries of the same slide replace it");
            C(b.Offer(Cand(SkiChirpEvent.Slide, 1, 203, t + 2, R.SlideCutOff)) == SkiChirpOffer.Duplicate && b.Queue[0].Detail == R.SlideHurt,
              W, "a lesser fact of the same slide: duplicate");
            C(b.Offer(Cand(SkiChirpEvent.NoPower, 1, 11, t + 3)) == SkiChirpOffer.Queued, W, "a power stop queued");
            C(b.TryPick(t + 4, out SkiChirpCandidate c) && c.Event == SkiChirpEvent.Slide && c.Subject == 203, W, "the slide goes before the stop");
            b.Commit(c, SkiChirpKind.AvalancheHurt, t + 4);
            C(b.SlidesToday == 1, W, "one slide said");
            C(b.Offer(Cand(SkiChirpEvent.Slide, 1, 203, t + 5, R.SlideCutOff)) == SkiChirpOffer.Duplicate, W, "a slide already said stays said");
            C(b.Offer(Cand(SkiChirpEvent.Slide, 1, 204, t + 6, R.SlideRoad)) == SkiChirpOffer.Queued, W, "a second slide queued");
            C(b.Offer(Cand(SkiChirpEvent.Slide, 2, 205, t + 7, R.SlideHurt)) == SkiChirpOffer.Limit, W, "a third slide that day: SlidesPerDay");
            // a slide outside the ski areas: its street first, then the buildings it hit (another place), one chirp; it counts as a slide of the day
            var map = Book();
            C(R.EventOf(SkiDayEventKind.MapSlide, 2, 0) == SkiChirpEvent.None, W, "the ledger's map slide line makes no chirp of its own (OfferMapSlide does)");
            C(map.Offer(Cand(SkiChirpEvent.Slide, 301, -900, t, R.SlideStreet)) == SkiChirpOffer.Queued &&
              map.Offer(Cand(SkiChirpEvent.Slide, 302, -900, t + 1, R.SlideBuildings)) == SkiChirpOffer.Replaced, W, "a map slide: the buildings replace the street");
            C(map.Queue.Count == 1 && map.TryPick(t + 2, out SkiChirpCandidate hit) && hit.Sign == 302 && hit.Detail == R.SlideBuildings, W, "and the chirp links their place");
            C(map.Offer(Cand(SkiChirpEvent.Slide, 1, -900, t + 3, R.SlideCutOff)) == SkiChirpOffer.Queued && R.SlideCutOff < R.SlideBuildings && R.SlideBuildings < R.SlideHurt,
              W, "cut off < buildings < hurt");

            // the all-clear: once per area and day
            var a = Book();
            C(a.Offer(Cand(SkiChirpEvent.AllClear, 1, 1, t)) == SkiChirpOffer.Queued, W, "all-clear queued");
            C(a.Offer(Cand(SkiChirpEvent.AllClear, 1, 1, t + 1)) == SkiChirpOffer.Duplicate, W, "the same area again: duplicate");
            C(a.Offer(Cand(SkiChirpEvent.AllClear, 2, 2, t + 1)) == SkiChirpOffer.Queued, W, "another area queued");
            C(a.TryPick(t + 2, out SkiChirpCandidate d) && d.Sign == 1, W, "the older all-clear goes");
            a.Commit(d, SkiChirpKind.PatrolAllClear, t + 2);
            C(a.Offer(Cand(SkiChirpEvent.AllClear, 1, 1, t + 3)) == SkiChirpOffer.Duplicate, W, "area 1 already said today");
            C(R.MaxWaitHours(SkiChirpEvent.Slide) == 3.0 && R.MaxWaitHours(SkiChirpEvent.AllClear) == 2.0 && R.SlidesPerDay == 2, W, "the slide constants");
        }

        // CH-K
        private static void Constants()
        {
            const string W = "chirps/CH-K constants";
            C(R.DayCap == 3 && R.SpacingHours == 2.0 && R.NoPowerPerDay == 2 && R.PowderPerSeason == 2, W, "design 3.5: 3 a day, 2 h apart, 2 stops, 2 powder");
            C(R.RecordMin == 50 && R.RecordMonthsMin == 3, W, "design 3.3 event 3");
            C(R.PowderDeepAt >= SkiResortDayRules.PowderMarkAt, W, "deep powder is a powder day");
            C(SkiChirpBook.SpacingFrames == SkiResortDayRules.HoldFrames(2.0), W, "spacing in frames");
        }
    }
}
