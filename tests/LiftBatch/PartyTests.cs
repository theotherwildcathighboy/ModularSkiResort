// PartyTests - families on the lifts, T335 (SkiPartyRules.cs). Where-tags `party/...`.
// - PT-1 line order: a party stands together (party key between the ready frame and the index); holding first and FIFO stay as in
//        LD-1; a solo with the same ready frame sorts by its own index against the party key.
// - PT-2 seat plan: party 2 + solo on a triple -> [P P S]; party 4 on a triple -> [P P P] then [P]; party 3 with 1 seat left waits and
//        the solo behind fills the seat; party 4 on a part-full triple waits (needs an empty carrier); gondola 8 / tram 100 seat any
//        party of 1-8 in one carrier; a regrouping party does not block the solos behind it.
// - PT-3 party deadline = the earliest (wrap-safe), skill = the minimum, speed = capped at the party minimum.
// - PT-4 regroup: all here -> board; one elsewhere and the wait under the cap -> wait; at the cap -> split; a member out of custody is
//        dropped by the caller, then the rest boards.
// - PT-5 route cache: same place within CacheFrames -> hit; outside the window or another place -> miss; a stamp in the future -> miss.
// - PT-6 rebuild at load: same household + lodge + day -> one party; another lodge -> two; a lone member or a non-day rider -> none.
// - PT-7 closing: one member's Leave -> the whole party leaves.
// - PT-D the dissolve (risks 1 and 2): all or nothing (any refused member -> no write at all), every follower loses GroupMember and its
//        path, the leader buffer cleared exactly once, never removed (the op does not exist), the leader keeps no GroupMember op.
// T350 (test slot 2 section E, docs/research/1.1/TEST-SLOT-2-REPORT.md "T350 fixes"):
// - T350-OFF  families switched off: no regroup wait and no timeout (Board at once), no party rebuilt at a load, no rejoin. Slot 2 S0
//             logged 5 regroup waits / 4 timeouts with 0 families taken: all on the 8 parties the load had rebuilt before the switch.
// - T350-WAIT a regroup wait sample is the wait for the members and ends at the cap: never over RegroupMaxFrames (slot 2: 5484 frames,
//             the cap plus the frames to the next boarding check).
// - T350-REJOIN a skier on a run at the save joins its household at the next line also when the other member was on a chair or in line
//             at the save (a two-member family split between a chair and a run: the rebuild leaves the chair member alone, so before
//             the fix the skier waited for another skier that never came).
// - T350-ADOPT two loads in a row: the adoption waits for the lift loops again on the second load (before the fix the frame counter
//             was never reset, so every later load of a session adopted at once with "0 lifts known").
// - T350-LIFT the load rebuild groups one household only on one lift (a pre-1.1 save holds same-household solos on different lifts:
//             slot 2 S0 rebuilt 8 such "families", 4 of 5 regroups timed out).
// r9 (test slot 3 section E, docs/research/1.1/R9-SLOT3-SIM-REPORT.md):
// - R9-MEET  the load rebuild groups only riders that can meet: the same carrier or line, or carriers of one loop lift within MeetM
//            (a party larger than a carrier). Same-household riders on chairs minutes apart, or one in line and one on a chair, are
//            no party (slot 3: 9 families rebuilt where the save held 5 parties, 8 of 12 regroup waits ran to the cap). Tram: same cabin.
// - R9-REACH a regroup waits only for members that can reach the line before the cap (in it but not ready, or skiing within ReachM).
//            On a lift, in another line or skiing far: dropped at once (no wait, no timeout). Going home: counts nowhere.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class PartyTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Pt1Order();
            Pt2Seats();
            Pt3Values();
            Pt4Regroup();
            Pt5Cache();
            Pt6Rebuild();
            Pt7Closing();
            PtDDissolve();
            T350Off();
            T350Wait();
            T350Rejoin();
            T350Adopt();
            T350Lift();
            R9Meet();
            R9Reach();
            s_Check = null;
        }

        private static void T350Off()
        {
            const string W = "party/T350-OFF";
            uint since = 1000;
            // slot 2 S0: a party rebuilt at the load, one member ready in line, one elsewhere, families switched off after the load
            s_Check(SkiPartyRules.Regroup(1, 1, since, since + 16, false) == RegroupDecision.Board, W, "off: a member elsewhere -> board at once (no wait)");
            s_Check(SkiPartyRules.Regroup(1, 1, since, since + 5484, false) == RegroupDecision.Board, W, "off: past the cap -> board, never a timeout");
            s_Check(SkiPartyRules.Regroup(1, 1, since, since + 16, true) == RegroupDecision.Wait, W, "on: unchanged (wait under the cap)");
            var riders = new List<LoadRider> { R(7, 1, 1, true), R(7, 1, 1, true), R(8, 2, 1, true), R(8, 2, 1, true) };
            var party = new int[riders.Count];
            int n = SkiPartyRules.GroupByHousehold(riders, party, false);
            s_Check(n == 0 && party[0] == 0 && party[1] == 0 && party[2] == 0 && party[3] == 0, W, $"off: no party rebuilt at a load ({n})");
            s_Check(SkiPartyRules.GroupByHousehold(riders, party, true) == 2, W, "on: two households rebuilt (unchanged)");
            s_Check(SkiPartyRules.Rejoin(false, true, true, RejoinPartner.SaveRider) == RejoinAction.None, W, "off: no rejoin into a party");
        }

        private static void T350Wait()
        {
            const string W = "party/T350-WAIT";
            uint since = 1000;
            uint cap = SkiPartyRules.RegroupMaxFrames;
            s_Check(SkiPartyRules.WaitSample(since, since + 5484) == cap, W, $"slot 2's 5484-frame sample counts as the cap ({SkiPartyRules.WaitSample(since, since + 5484)})");
            s_Check(SkiPartyRules.WaitSample(since, since + 40000) == cap, W, "a stale wait (members gone for hours) counts as the cap");
            s_Check(SkiPartyRules.WaitSample(since, since + 300) == 300, W, "a short wait counts as it is");
            s_Check(SkiPartyRules.WaitSample(uint.MaxValue - 10, 20) == 31, W, "wrap-safe");
            s_Check(SkiPartyRules.WaitSample(2000, 1000) == 0, W, "a stamp after now (a stale party across a load) counts 0");
        }

        private static void T350Adopt()
        {
            const string W = "party/T350-ADOPT";
            var wait = new AdoptWait();
            wait.OnLoad();
            bool early = false;
            for (int f = 0; f < 50; f++)
                early |= wait.Tick(0);
            s_Check(!early, W, "load 1: no loop known for 50 frames -> still waiting");
            s_Check(wait.Tick(5), W, "load 1: loops known -> adopt");
            for (int f = 0; f < 5000; f++)
                wait.Tick(5);   // the session plays on (the system ticks every frame)
            wait.OnLoad();      // load 2 in the same session
            s_Check(!wait.Tick(0), W, "load 2: the first frame with no loop known waits (before the fix: adopted at once, 0 lifts known)");
            bool late = false;
            for (int f = 1; f < AdoptWait.MaxFrames - 1; f++)
                late |= wait.Tick(0);
            s_Check(!late, W, "load 2: waits up to the cap like load 1");
            s_Check(wait.Tick(0), W, "load 2: at the cap with no loop -> adopt anyway (riders never stay unadopted)");
        }

        private static void T350Lift()
        {
            const string W = "party/T350-LIFT";
            // household 7: two riders at lodge 1 on lift 11 -> a party; household 8: two riders at lodge 1 on lifts 11 and 12 -> none
            var riders = new List<LoadRider> { R(7, 1, 11, true), R(7, 1, 11, true), R(8, 1, 11, true), R(8, 1, 12, true) };
            var party = new int[riders.Count];
            int n = SkiPartyRules.GroupByHousehold(riders, party, true);
            s_Check(n == 1 && party[0] != 0 && party[0] == party[1], W, $"same household, same lodge, same lift -> one party ({n})");
            s_Check(party[2] == 0 && party[3] == 0, W, "same household on two lifts -> no party (they came separately)");
        }

        private static void T350Rejoin()
        {
            const string W = "party/T350-REJOIN";
            // slot 2 census: every family was two members. Member A on a chair at the save, member B skiing a run.
            var atLoad = new List<LoadRider> { R(7, 1, 1, true), R(9, 1, 1, true) };   // A (household 7) and an unrelated rider
            var party = new int[atLoad.Count];
            s_Check(SkiPartyRules.GroupByHousehold(atLoad, party, true) == 0 && party[0] == 0, W, "the rebuild leaves A alone (one table rider of household 7)");
            // B comes back into a line: no party at its lodge, its partner A is a save rider in custody
            s_Check(SkiPartyRules.Rejoin(true, true, false, RejoinPartner.SaveRider) == RejoinAction.Form, W,
                    "B forms a party with A, the chair rider of the save (before the fix: none, B waited for another skier)");
            s_Check(SkiPartyRules.Rejoin(true, true, false, RejoinPartner.ReturnedSkier) == RejoinAction.Form, W, "two skiers of the save: the second forms it");
            s_Check(SkiPartyRules.Rejoin(true, true, true, RejoinPartner.None) == RejoinAction.Join, W, "a rebuilt party at its lodge: join");
            s_Check(SkiPartyRules.Rejoin(true, true, false, RejoinPartner.None) == RejoinAction.None, W, "nobody of its household in custody: none");
            s_Check(SkiPartyRules.Rejoin(true, false, true, RejoinPartner.SaveRider) == RejoinAction.None, W, "household unknown: none");
        }

        /// <summary>A day rider at a load in the line anchor 1 (the old tuple tests: every rider of a key can meet).</summary>
        private static LoadRider R(int household, int lodge, int lift, bool day) => new LoadRider(household, lodge, lift, day);

        /// <summary>A day rider on carrier <paramref name="vehicle"/> of lift <paramref name="lift"/> at <paramref name="x"/> meters along x.</summary>
        private static LoadRider Chair(int household, int lift, int vehicle, float x, bool shuttle = false) =>
            new LoadRider(household, 1, lift, true, vehicle, true, shuttle, new float3(x, 0f, 0f));

        private static void R9Meet()
        {
            const string W = "party/R9-MEET";
            float m = SkiPartyRules.MeetM;
            // slot 3 E: one household on one lift, its members on chairs minutes apart (a lift of ~1 km at 2.5 m/s)
            var apart = new List<LoadRider> { Chair(7, 11, 100, 0f), Chair(7, 11, 140, 600f) };
            var party = new int[apart.Count];
            s_Check(SkiPartyRules.GroupByHousehold(apart, party, true) == 0 && party[0] == 0 && party[1] == 0, W,
                    "same household and lift, chairs 600 m apart -> no party (before r9: one, and its regroup ran to the cap)");
            var same = new List<LoadRider> { Chair(7, 11, 100, 0f), Chair(7, 11, 100, 0f), Chair(8, 11, 100, 0f) };
            party = new int[same.Count];
            s_Check(SkiPartyRules.GroupByHousehold(same, party, true) == 1 && party[0] != 0 && party[0] == party[1] && party[2] == 0, W,
                    "two of one household on one chair -> a party; a stranger on that chair -> none");
            // a family of 4 on a triple at the save: 3 on one chair, 1 on the next (15 m), plus a cousin 3 chairs farther (45 m + 15 m)
            var four = new List<LoadRider> { Chair(7, 11, 100, 0f), Chair(7, 11, 100, 0f), Chair(7, 11, 100, 0f), Chair(7, 11, 101, 15f),
                                             Chair(7, 11, 104, 15f + m + 1f) };
            party = new int[four.Count];
            int n = SkiPartyRules.GroupByHousehold(four, party, true);
            s_Check(n == 1 && party[0] == party[3] && party[0] != 0 && party[4] == 0, W,
                    $"a family over two chairs 15 m apart -> one party; a member more than MeetM ({m} m) beyond -> none ({n})");
            // chains: three chairs 30 m apart each link to the next
            var chain = new List<LoadRider> { Chair(7, 11, 100, 0f), Chair(7, 11, 101, 30f), Chair(7, 11, 102, 60f) };
            party = new int[chain.Count];
            s_Check(SkiPartyRules.GroupByHousehold(chain, party, true) == 1 && party[0] == party[2] && party[0] != 0, W, "chairs linked in a chain -> one party");
            // one in the line (anchor 1), one on a chair right above the base: they never meet
            var mixed = new List<LoadRider> { R(7, 1, 11, true), Chair(7, 11, 100, 5f) };
            party = new int[mixed.Count];
            s_Check(SkiPartyRules.GroupByHousehold(mixed, party, true) == 0, W, "one in the line, one on a chair -> no party (the chair is a lap ahead)");
            // two in one line -> a party (they board together)
            var line = new List<LoadRider> { R(7, 1, 11, true), R(7, 1, 11, true) };
            party = new int[line.Count];
            s_Check(SkiPartyRules.GroupByHousehold(line, party, true) == 1, W, "two in one line -> a party");
            // the tram: two cabins pass each other mid-line; only the same cabin is a party
            var tram = new List<LoadRider> { Chair(7, 12, 200, 0f, true), Chair(7, 12, 201, 5f, true) };
            party = new int[tram.Count];
            s_Check(SkiPartyRules.GroupByHousehold(tram, party, true) == 0, W, "two tram cabins passing 5 m apart -> no party");
            var tramOne = new List<LoadRider> { Chair(7, 12, 200, 0f, true), Chair(7, 12, 200, 0f, true) };
            party = new int[tramOne.Count];
            s_Check(SkiPartyRules.GroupByHousehold(tramOne, party, true) == 1, W, "two in one tram cabin -> a party");
            // other lifts stay apart even when close (T350-LIFT unchanged)
            var lifts = new List<LoadRider> { Chair(7, 11, 100, 0f), Chair(7, 12, 300, 3f) };
            party = new int[lifts.Count];
            s_Check(SkiPartyRules.GroupByHousehold(lifts, party, true) == 0, W, "two lifts side by side -> no party");
            party = new int[same.Count];
            s_Check(SkiPartyRules.GroupByHousehold(same, party, false) == 0 && party[0] == 0, W, "families off: none (T350-OFF unchanged)");
        }

        private static void R9Reach()
        {
            const string W = "party/R9-REACH";
            float r = SkiPartyRules.ReachM;
            // PlaceOf(readyHere, inTable, goingHome, onLift, atThisLine, onCustodyVehicle, distM)
            s_Check(SkiPartyRules.PlaceOf(true, true, false, false, true, false, 0f) == MemberPlace.ReadyHere, W, "ready in this line");
            s_Check(SkiPartyRules.PlaceOf(false, true, false, false, true, false, 0f) == MemberPlace.HereNotReady, W, "in this line, not ready yet");
            s_Check(SkiPartyRules.PlaceOf(false, true, false, true, false, false, 0f) == MemberPlace.OnLift, W, "on a chair");
            s_Check(SkiPartyRules.PlaceOf(false, true, false, false, false, false, 0f) == MemberPlace.OtherLine, W, "in another line");
            s_Check(SkiPartyRules.PlaceOf(false, true, true, true, false, false, 0f) == MemberPlace.GoingHome, W, "going home wins over its place");
            s_Check(SkiPartyRules.PlaceOf(false, false, false, false, false, true, r) == MemberPlace.SkiingNear, W, "skiing at ReachM -> near");
            s_Check(SkiPartyRules.PlaceOf(false, false, false, false, false, true, r + 1f) == MemberPlace.SkiingFar, W, "skiing beyond ReachM -> far");
            s_Check(SkiPartyRules.PlaceOf(false, false, false, false, false, false, 0f) == MemberPlace.Gone, W, "no custody vehicle -> gone");
            s_Check(SkiPartyRules.CanReach(MemberPlace.HereNotReady) && SkiPartyRules.CanReach(MemberPlace.SkiingNear), W, "here or skiing near: reach");
            s_Check(!SkiPartyRules.CanReach(MemberPlace.OnLift) && !SkiPartyRules.CanReach(MemberPlace.OtherLine) &&
                    !SkiPartyRules.CanReach(MemberPlace.SkiingFar) && !SkiPartyRules.CanReach(MemberPlace.Gone) &&
                    !SkiPartyRules.CanReach(MemberPlace.ReadyHere) && !SkiPartyRules.CanReach(MemberPlace.GoingHome), W,
                    "on a lift, in another line, skiing far, gone: no reach (ready here and going home count apart)");
            // slot 3 E after the reload: a member ready here, its partner on a chair of the same lift -> nobody to wait for: board now
            var at = new List<MemberPlace> { MemberPlace.ReadyHere, MemberPlace.OnLift };
            SkiPartyRules.CountPlaces(at, out int here, out int reach, out int unreach, out int gone);
            s_Check(here == 1 && reach == 0 && unreach == 1 && gone == 0, W, $"count: 1 here, 1 unreachable ({here}/{reach}/{unreach}/{gone})");
            s_Check(SkiPartyRules.Regroup(here, reach, 1000, 1001, true) == RegroupDecision.Board, W, "partner on a chair -> board at once (before r9: wait, timeout at 5461)");
            // a partner skiing near: wait as before, split at the cap
            at = new List<MemberPlace> { MemberPlace.ReadyHere, MemberPlace.SkiingNear, MemberPlace.GoingHome, MemberPlace.Gone };
            SkiPartyRules.CountPlaces(at, out here, out reach, out unreach, out gone);
            s_Check(here == 1 && reach == 1 && unreach == 0 && gone == 1, W, $"count: going home nowhere, gone apart ({here}/{reach}/{unreach}/{gone})");
            s_Check(SkiPartyRules.Regroup(here, reach, 1000, 1100, true) == RegroupDecision.Wait, W, "partner skiing near -> wait");
            s_Check(SkiPartyRules.Regroup(here, reach, 1000, 1000 + SkiPartyRules.RegroupMaxFrames, true) == RegroupDecision.Split, W, "still not here at the cap -> split");
            // the constants fit the cap: ReachM at the slowest party pace (5.6 m/s) arrives before the cap; MeetM chairs reach the top in the cache
            s_Check(r / 5.6f * 60f < SkiPartyRules.RegroupMaxFrames, W, $"ReachM at 5.6 m/s = {r / 5.6f * 60f:0} frames < cap {SkiPartyRules.RegroupMaxFrames}");
            s_Check(SkiPartyRules.MeetM / SkiCatalog.FixedGrip.SpeedMps * 60f < SkiPartyRules.CacheFrames, W,
                    $"MeetM at the slowest lift = {SkiPartyRules.MeetM / SkiCatalog.FixedGrip.SpeedMps * 60f:0} frames < CacheFrames {SkiPartyRules.CacheFrames}");
        }

        private struct Entry
        {
            public bool Holding;
            public uint Ready;
            public int Key, Index, Party;
        }

        private static void Pt1Order()
        {
            const string W = "party/PT-1";
            // a party of 3 (key 40) arriving at frame 100 with a solo 41 and a solo 39 at the same frame, a solo 50 at frame 90
            var list = new List<Entry>
            {
                new Entry { Ready = 100, Key = 40, Index = 77, Party = 1 },
                new Entry { Ready = 100, Key = 41, Index = 41 },
                new Entry { Ready = 100, Key = 40, Index = 40, Party = 1 },
                new Entry { Ready = 100, Key = 39, Index = 39 },
                new Entry { Ready = 100, Key = 40, Index = 12, Party = 1 },
                new Entry { Ready = 90, Key = 50, Index = 50 },
                new Entry { Holding = true, Ready = 500, Key = 99, Index = 99 },
            };
            list.Sort((a, b) => SkiPartyRules.LineOrder(a.Holding, a.Ready, a.Key, a.Index, b.Holding, b.Ready, b.Key, b.Index));
            var order = string.Join(",", list.ConvertAll(e => e.Index));
            s_Check(order == "99,50,39,12,40,77,41", W, $"holding, FIFO, then the party together by key, then the index inside: {order}");
            s_Check(SkiPartyRules.PartyKey(true, 40, 77) == 40 && SkiPartyRules.PartyKey(false, 40, 77) == 77, W, "party key: the party's, else own index");
            // with every key = own index the order is LD-1's
            s_Check(SkiPartyRules.LineOrder(true, 900, 5, 5, false, 100, 1, 1) < 0, W, "holding before line (as LD-1)");
            s_Check(SkiPartyRules.LineOrder(false, 100, 9, 9, false, 200, 1, 1) < 0, W, "earlier first (as LD-1)");
            s_Check(SkiPartyRules.LineOrder(false, 200, 1, 1, false, 200, 9, 9) < 0, W, "tie by index (as LD-1)");
            s_Check(SkiPartyRules.LineOrder(false, uint.MaxValue - 5, 1, 1, false, 10, 2, 2) < 0, W, "wrap (as LD-1)");
        }

        private static string Plan(int used, int seats, int[] party, bool[] may)
        {
            var board = new List<int>();
            SkiPartyRules.PlanSeats(used, seats, party, may, board);
            return string.Join(",", board);
        }

        private static bool[] All(int n, bool v = true)
        {
            var a = new bool[n];
            for (int i = 0; i < n; i++) a[i] = v;
            return a;
        }

        private static void Pt2Seats()
        {
            const string W = "party/PT-2";
            // party 2 + solo on a triple
            s_Check(Plan(0, 3, new[] { 1, 1, 0 }, All(3)) == "0,1,2", W, "party 2 + solo on a triple -> [P P S]");
            // party 4 on a triple: three take the empty carrier, the fourth keeps the head and takes the next one alone first
            s_Check(Plan(0, 3, new[] { 1, 1, 1, 1, 0 }, All(5)) == "0,1,2", W, "party 4 on a triple -> [P P P]");
            s_Check(Plan(0, 3, new[] { 1, 0, 0 }, All(3)) == "0,1,2", W, "the fourth then [P S S] on the next triple");
            // party 3 with 1 seat left: waits, the solo behind fills
            s_Check(Plan(2, 3, new[] { 1, 1, 1, 0 }, All(4)) == "3", W, "party 3 with 1 seat left waits; the solo behind fills it");
            // party 4 on a part-full triple: waits for an empty carrier
            s_Check(Plan(1, 3, new[] { 1, 1, 1, 1, 0, 0 }, All(6)) == "4,5", W, "party 4 on a part-full triple waits; solos fill");
            // a regrouping party does not block the solos behind it
            s_Check(Plan(0, 4, new[] { 1, 1, 0, 0 }, new[] { false, false, true, true }) == "2,3", W, "regrouping party skipped, solos board");
            // gondola 8 and tram 100: any party 1..8 in one carrier
            bool ok = true;
            for (int size = 1; size <= 8; size++)
            {
                var p = new int[size];
                for (int i = 0; i < size; i++) p[i] = 1;
                ok &= Plan(0, 8, p, All(size)).Split(',').Length == size && Plan(0, 100, p, All(size)).Split(',').Length == size;
            }
            s_Check(ok, W, "gondola 8 / tram 100 seat any party of 1-8 in one carrier");
            // two parties: the second fits the rest, then a third does not and waits
            s_Check(Plan(0, 8, new[] { 1, 1, 1, 2, 2, 2, 2, 3, 3 }, All(9)) == "0,1,2,3,4,5,6", W, "two parties of 3 + 4 in a cabin of 8, the third waits");
            // members adjacent in seat order: the plan keeps the line order inside a party
            s_Check(Plan(0, 4, new[] { 0, 1, 1, 1 }, All(4)) == "0,1,2,3", W, "solo then party: side by side in order");
            // a full carrier boards nobody
            s_Check(Plan(3, 3, new[] { 0, 1 }, All(2)) == "", W, "a full carrier boards nobody");
        }

        private static void Pt3Values()
        {
            const string W = "party/PT-3";
            s_Check(SkiPartyRules.EarlierDeadline(500, 300) == 300 && SkiPartyRules.EarlierDeadline(300, 500) == 300, W, "deadline = the earliest");
            s_Check(SkiPartyRules.EarlierDeadline(uint.MaxValue - 10, 20) == uint.MaxValue - 10, W, "deadline wrap-safe");
            s_Check(SkiPartyRules.MinSkill(140, 30) == 30, W, "skill = the minimum (a kid's green wins)");
            s_Check(Math.Abs(SkiPartyRules.CapSpeed(9f, 5.5f) - 5.5f) < 1e-6f, W, "speed capped at the party minimum");
            s_Check(Math.Abs(SkiPartyRules.CapSpeed(4f, 5.5f) - 4f) < 1e-6f, W, "a slower member keeps its own speed");
            s_Check(Math.Abs(SkiPartyRules.CapSpeed(7f, 0f) - 7f) < 1e-6f, W, "no party minimum: no cap");
        }

        private static void Pt4Regroup()
        {
            const string W = "party/PT-4";
            uint since = 1000;
            s_Check(SkiPartyRules.Regroup(3, 0, since, since + 10, true) == RegroupDecision.Board, W, "all present -> board");
            s_Check(SkiPartyRules.Regroup(2, 1, since, since + SkiPartyRules.RegroupMaxFrames - 1, true) == RegroupDecision.Wait, W, "member elsewhere, under the cap -> wait");
            s_Check(SkiPartyRules.Regroup(2, 1, since, since + SkiPartyRules.RegroupMaxFrames, true) == RegroupDecision.Split, W, "at the cap -> split");
            s_Check(SkiPartyRules.Regroup(0, 2, since, since + 99999, true) == RegroupDecision.Wait, W, "nobody here -> nothing to board");
            // a member out of custody: counted Gone, dropped by the caller, the rest boards
            var at = new List<MemberAt> { MemberAt.ReadyHere, MemberAt.Gone, MemberAt.ReadyHere };
            SkiPartyRules.CountMembers(at, out int here, out int elsewhere, out int gone);
            s_Check(here == 2 && elsewhere == 0 && gone == 1, W, "count by place");
            s_Check(SkiPartyRules.Regroup(here, elsewhere, since, since + 5, true) == RegroupDecision.Board, W, "gone member dropped -> board");
            s_Check(SkiPartyRules.RegroupMaxFrames == 5461u, W, "the cap is half a game hour (owner call 5)");
            s_Check(SkiPartyRules.Regroup(1, 1, uint.MaxValue - 100, 50, true) == RegroupDecision.Wait, W, "wrap-safe wait");
        }

        private static void Pt5Cache()
        {
            const string W = "party/PT-5";
            s_Check(SkiPartyRules.CacheHit(true, 1000, 1000), W, "same place, same frame -> hit (same chair)");
            s_Check(SkiPartyRules.CacheHit(true, 1000, 1000 + SkiPartyRules.CacheFrames - 1), W, "inside the window -> hit (next chair)");
            s_Check(!SkiPartyRules.CacheHit(true, 1000, 1000 + SkiPartyRules.CacheFrames), W, "outside the window -> own pick");
            s_Check(!SkiPartyRules.CacheHit(false, 1000, 1001), W, "another place -> own pick");
            s_Check(!SkiPartyRules.CacheHit(true, 2000, 1000), W, "a stamp after now (a stale cache across a load) -> own pick");
            s_Check(SkiPartyRules.CacheHit(true, uint.MaxValue - 5, 10), W, "wrap-safe");
        }

        private static void Pt6Rebuild()
        {
            const string W = "party/PT-6";
            var riders = new List<LoadRider>
            {
                R(7, 1, 1, true), R(7, 1, 1, true), R(7, 2, 1, true),   // household 7: two at lodge 1 -> one party; one at lodge 2 alone -> none
                R(8, 1, 1, true), R(8, 2, 1, true), R(8, 2, 1, true),   // household 8: one at lodge 1 alone; two at lodge 2 -> a second party
                R(9, 1, 1, false), R(9, 1, 1, true),                // household 9: one is no day rider -> no party
                R(0, 1, 1, true), R(0, 1, 1, true),                 // no household known -> none
            };
            var party = new int[riders.Count];
            int n = SkiPartyRules.GroupByHousehold(riders, party, true);
            s_Check(n == 2, W, $"two parties ({n})");
            s_Check(party[0] == party[1] && party[0] != 0 && party[2] == 0, W, "same household + lodge + day -> one party; another lodge alone -> none");
            s_Check(party[3] == 0 && party[4] == party[5] && party[4] != 0 && party[4] != party[0], W, "same household, another lodge -> another party");
            s_Check(party[6] == 0 && party[7] == 0, W, "a non-day rider breaks no party in");
            s_Check(party[8] == 0 && party[9] == 0, W, "no household -> no party");
        }

        private static void Pt7Closing()
        {
            const string W = "party/PT-7";
            s_Check(SkiPartyRules.PartyLineExit(new[] { LineExit.Stay, LineExit.Leave, LineExit.Stay }) == LineExit.Leave, W, "one member's Leave -> the whole party leaves");
            s_Check(SkiPartyRules.PartyLineExit(new[] { LineExit.Stay, LineExit.Stay }) == LineExit.Stay, W, "nobody leaves -> stay");
            // the party deadline is the earliest, so InLine says Leave for all at once
            uint dl = SkiPartyRules.EarlierDeadline(50000, 40000);
            s_Check(SkiLiftDayRules.InLine(40001, dl, 30000) == LineExit.Leave && SkiLiftDayRules.InLine(39000, dl, 30000) == LineExit.Stay, W,
                    "the party deadline drives InLine");
        }

        private static GroupMemberFacts Good(bool leader) => new GroupMemberFacts
        {
            Exists = true, Resident = true, HasGroupMember = !leader, FollowsLeader = !leader, HasTripSource = false, HasBuffer = leader,
        };

        private static void PtDDissolve()
        {
            const string W = "party/PT-D";
            var ops = new List<(int, DissolveOp)>();
            var family = new List<GroupMemberFacts> { Good(true), Good(false), Good(false), Good(false) };
            s_Check(SkiPartyRules.PlanDissolve(family, ops) == DissolveRefusal.None, W, "a family of 4 dissolves");
            int removeMember = 0, reset = 0, clear = 0, leaderMember = 0;
            foreach ((int m, DissolveOp op) in ops)
            {
                if (op == DissolveOp.RemoveGroupMember) { removeMember++; if (m == 0) leaderMember++; }
                if (op == DissolveOp.ResetPath) reset++;
                if (op == DissolveOp.ClearLeaderBuffer) { clear++; s_Check(m == 0, W, "the buffer cleared is the leader's"); }
            }
            s_Check(removeMember == 3 && reset == 3 && leaderMember == 0, W, "every follower loses GroupMember and its path; the leader none");
            s_Check(clear == 1, W, "risk 2: the leader buffer is cleared exactly once (no op removes it)");
            s_Check(!Enum.IsDefined(typeof(DissolveOp), "RemoveLeaderBuffer") && Enum.GetValues(typeof(DissolveOp)).Length == 3, W,
                    "risk 2: no dissolve op removes the buffer");
            // risk 1: any refused member -> no write at all (a partial dissolve leaves a follower walking beside a seated leader)
            var cases = new (int Member, Func<GroupMemberFacts, GroupMemberFacts> Break, DissolveRefusal Want)[]
            {
                (2, f => { f.Exists = false; return f; }, DissolveRefusal.Gone),
                (3, f => { f.Resident = false; return f; }, DissolveRefusal.Pet),
                (1, f => { f.HasTripSource = true; return f; }, DissolveRefusal.TripSource),
                (2, f => { f.FollowsLeader = false; return f; }, DissolveRefusal.BrokenRecord),
                (1, f => { f.HasGroupMember = false; return f; }, DissolveRefusal.BrokenRecord),
                (0, f => { f.HasGroupMember = true; return f; }, DissolveRefusal.BrokenRecord),
                (0, f => { f.HasBuffer = false; return f; }, DissolveRefusal.NoLeaderBuffer),
            };
            foreach (var c in cases)
            {
                var broken = new List<GroupMemberFacts>(family);
                broken[c.Member] = c.Break(broken[c.Member]);
                DissolveRefusal got = SkiPartyRules.PlanDissolve(broken, ops);
                s_Check(got == c.Want && ops.Count == 0, W, $"risk 1: member {c.Member} broken -> {got} (want {c.Want}) and no write ({ops.Count} ops)");
            }
            s_Check(SkiPartyRules.PlanDissolve(new List<GroupMemberFacts> { Good(true) }, ops) == DissolveRefusal.TooFew && ops.Count == 0, W, "a leader alone is no group");
        }
    }
}
