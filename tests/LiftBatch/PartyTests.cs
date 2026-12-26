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
// r10 (test slot 4 E 5b, docs/research/1.1/R10-SLOT4-SIM-REPORT.md):
// - R10-CAUSE   the r9 rule replayed: the wait from the closed line is past the cap when the first member reaches the new line after a
//               198 m walk (7114 frames > 5461): split. The r10 rule starts the wait again there (WaitStart).
// - R10-REROUTE a family rerouted by Close lift boards whole at the new line for a 198, 200, 600 m and LiftReachM walk (one wait, moved
//               once, regroupRerouteBoards +1, no timeout); a member left in the closed line is held over it (regroupRerouteHeld, once).
// - R10-LATE    a member that cannot come in time leaves at once (regroupUnreachable, no timeout): still on its way to the closed lift
//               when the walk alone is over the cap, or ready at the new line after the cap (HereLate). A held member that never comes
//               still ends at the cap (the guard).
// T351a (critique M1, in R9-REROUTE's table): a member on a lunch seat is AtLunch: ignored by the gate, never dropped as unreachable.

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
            R117HomeWait();
            s_Check = null;
        }

        /// <summary>No family stands in a closed lift's line after the last ride.</summary>
        private static void R117HomeWait()
        {
            const string W = "R117-D10";
            s_Check(!SkiPartyRules.HomeWaitEnds(1, false, true), W, "open lift, a member elsewhere, under the cap: the family waits (unchanged)");
            s_Check(SkiPartyRules.HomeWaitEnds(0, false, true), W, "open lift, nobody elsewhere: home together (unchanged)");
            s_Check(SkiPartyRules.HomeWaitEnds(2, true, true), W, "open lift, past the cap: home (unchanged)");
            s_Check(SkiPartyRules.HomeWaitEnds(2, false, false), W, "closed lift (night, season, player): home at once, no wait in its line");
            s_Check(SkiPartyRules.HomeWaitInLine(true) && !SkiPartyRules.HomeWaitInLine(false), W,
                    "a member whose run ends home waits in the line only while the lift takes riders");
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
            s_Check(SkiPartyRules.PlaceOf(false, true, false, true, false, false, 0f, true) == MemberPlace.OnLiftNear, W, "on a chair of a lift that ends near");
            s_Check(SkiPartyRules.PlaceOf(false, true, true, true, false, false, 0f, true) == MemberPlace.GoingHome, W, "going home wins over a near lift");
            s_Check(SkiPartyRules.CanReach(MemberPlace.HereNotReady) && SkiPartyRules.CanReach(MemberPlace.SkiingNear) &&
                    SkiPartyRules.CanReach(MemberPlace.OnLiftNear), W, "here, skiing near, on a lift that ends near: reach");
            s_Check(!SkiPartyRules.CanReach(MemberPlace.OnLift) && !SkiPartyRules.CanReach(MemberPlace.OtherLine) &&
                    !SkiPartyRules.CanReach(MemberPlace.SkiingFar) && !SkiPartyRules.CanReach(MemberPlace.Gone) &&
                    !SkiPartyRules.CanReach(MemberPlace.ReadyHere) && !SkiPartyRules.CanReach(MemberPlace.GoingHome), W,
                    "on this or a far lift, in another line, skiing far, gone: no reach (ready here and going home count apart)");
            float slow = SkiCarrierRules.SpeedMps[0];
            // the constants fit the cap: ReachM at the slowest party pace arrives before the cap; MeetM chairs reach the top in the cache
            s_Check(SkiPartyRules.SkiFrames(r) < SkiPartyRules.RegroupMaxFrames, W,
                    $"ReachM at {slow} m/s = {SkiPartyRules.SkiFrames(r)} frames < cap {SkiPartyRules.RegroupMaxFrames}");
            s_Check(SkiPartyRules.SkiFrames(r) == (uint)System.Math.Ceiling(r / slow * 60f), W, "SkiFrames uses SkiCarrierRules.SpeedMps[0]");
            s_Check(SkiPartyRules.MeetM / SkiCatalog.FixedGrip.SpeedMps * 60f < SkiPartyRules.CacheFrames, W,
                    $"MeetM at the slowest lift = {SkiPartyRules.MeetM / SkiCatalog.FixedGrip.SpeedMps * 60f:0} frames < CacheFrames {SkiPartyRules.CacheFrames}");
            R9Gate();
            R9Lift();
            R9Reroute();
            R10Cause();
            R10Reroute();
            R10Late();
        }

        /// <summary>Applies GatePlan + Regroup as SkiRiderSystem.RegroupGate does (r9 review 4: the test runs the gate's own rule).</summary>
        private static RegroupDecision Gate(List<MemberPlace> at, uint waitSince, uint now, out int drop, out int leave)
        {
            var acts = new List<GateAct>();
            SkiPartyRules.GatePlan(at, acts, out int ready, out int wait, out drop, out leave);
            return SkiPartyRules.Regroup(ready, wait, waitSince, now, true);
        }

        private static void R9Gate()
        {
            const string W = "party/R9-GATE";
            var acts = new List<GateAct>();
            var at = new List<MemberPlace> { MemberPlace.ReadyHere, MemberPlace.OnLift, MemberPlace.SkiingNear, MemberPlace.GoingHome,
                                             MemberPlace.Gone, MemberPlace.OtherLine, MemberPlace.OnLiftNear, MemberPlace.HereNotReady,
                                             MemberPlace.SkiingFar };
            SkiPartyRules.GatePlan(at, acts, out int ready, out int wait, out int drop, out int leave);
            s_Check(acts.Count == at.Count && acts[0] == GateAct.Ready && acts[1] == GateAct.Drop && acts[2] == GateAct.Wait &&
                    acts[3] == GateAct.Ignore && acts[4] == GateAct.Leave && acts[5] == GateAct.Drop && acts[6] == GateAct.Wait &&
                    acts[7] == GateAct.Wait && acts[8] == GateAct.Drop, W, "one act per member, in member order");
            s_Check(ready == 1 && wait == 3 && drop == 3 && leave == 1, W, $"counts 1 ready, 3 wait, 3 drop, 1 leave ({ready}/{wait}/{drop}/{leave})");
            // slot 3 E after the reload: a member ready here, its partner on a chair of the same lift -> nobody to wait for: board now
            at = new List<MemberPlace> { MemberPlace.ReadyHere, MemberPlace.OnLift };
            s_Check(Gate(at, 1000, 1001, out drop, out _) == RegroupDecision.Board && drop == 1, W,
                    "partner on a chair of this lift -> dropped, board at once (before r9: wait, timeout at 5461)");
            // a partner skiing near: wait as before, split at the cap
            at = new List<MemberPlace> { MemberPlace.ReadyHere, MemberPlace.SkiingNear, MemberPlace.GoingHome, MemberPlace.Gone };
            s_Check(Gate(at, 1000, 1100, out drop, out leave) == RegroupDecision.Wait && drop == 0 && leave == 1, W,
                    "partner skiing near -> wait (going home holds nobody, gone leaves)");
            s_Check(Gate(at, 1000, 1000 + SkiPartyRules.RegroupMaxFrames, out _, out _) == RegroupDecision.Split, W, "still not here at the cap -> split");
            at = new List<MemberPlace> { MemberPlace.ReadyHere, MemberPlace.ReadyHere };
            s_Check(Gate(at, 1000, 1000, out _, out _) == RegroupDecision.Board, W, "all ready -> board");
        }

        /// <summary>r9 review 1: a family larger than one carrier on a short connector.</summary>
        private static void R9Lift()
        {
            const string W = "party/R9-LIFT";
            // fixed grip triple, 300 m at 2.5 m/s: a 7200-frame ride; chairs 15 m = 6 s = 360 frames apart
            float spacing = SkiCatalog.FixedGrip.DesignSpacingM, speed = SkiCatalog.FixedGrip.SpeedMps;
            uint ride = 7200u, behind = (uint)System.Math.Round(spacing / speed * 60f);
            s_Check(behind == 360u, W, $"the next fixed grip chair is {behind} frames behind (15 m at 2.5 m/s = 6 s)");
            uint boarded4 = 50_000u, now = boarded4 + ride - behind;   // chair 1 unloads; its 3 ski 60 m to lift B and are ready at once
            uint left = SkiPartyRules.RideLeft(ride, boarded4, now);
            s_Check(left == behind, W, $"member 4 is {left} frames from its top");
            s_Check(SkiPartyRules.LiftCanReach(false, 60f, left), W, "another lift, top 60 m from this line, 6 s of ride left: reach");
            s_Check(SkiPartyRules.PlaceOf(false, true, false, true, false, false, 0f, SkiPartyRules.LiftCanReach(false, 60f, left)) ==
                    MemberPlace.OnLiftNear, W, "member 4 -> OnLiftNear");
            var at = new List<MemberPlace> { MemberPlace.ReadyHere, MemberPlace.ReadyHere, MemberPlace.ReadyHere, MemberPlace.OnLiftNear };
            s_Check(Gate(at, now, now, out int drop, out _) == RegroupDecision.Wait && drop == 0, W,
                    "3 ready, member 4 on the chair behind -> the family waits (as before r9), nobody dropped");
            at[3] = MemberPlace.HereNotReady;
            s_Check(Gate(at, now, now + 700, out drop, out _) == RegroupDecision.Wait && drop == 0, W, "member 4 skiing into the line -> wait");
            at[3] = MemberPlace.ReadyHere;
            s_Check(Gate(at, now, now + 1100, out _, out _) == RegroupDecision.Board, W, "member 4 ready -> all 4 board together");
            // the limits
            s_Check(!SkiPartyRules.LiftCanReach(true, 0f, 0u), W, "this line's own lift: a lap away, no reach");
            s_Check(!SkiPartyRules.LiftCanReach(false, SkiPartyRules.ReachM + 1f, 0u), W, "a top beyond ReachM: no reach");
            s_Check(SkiPartyRules.LiftCanReach(false, SkiPartyRules.ReachM, 0u), W, "a top at ReachM, ride over: reach");
            uint fit = SkiPartyRules.RegroupMaxFrames - SkiPartyRules.SkiFrames(60f);
            s_Check(SkiPartyRules.LiftCanReach(false, 60f, fit) && !SkiPartyRules.LiftCanReach(false, 60f, fit + 1u), W,
                    $"ride left + ski down must fit the cap ({fit} frames left fits, {fit + 1} does not)");
            s_Check(!SkiPartyRules.LiftCanReach(false, float.NaN, 0u), W, "an unknown distance: no reach");
            s_Check(SkiPartyRules.RideLeft(ride, 0u, now) == ride, W, "boarded unknown (0, adopted at a load): the whole ride");
            s_Check(SkiPartyRules.RideLeft(ride, now + 5u, now) == ride, W, "boarded after now: the whole ride (wrap-safe)");
            s_Check(SkiPartyRules.RideLeft(ride, 100u, 100u + ride + 9u) == 0u, W, "ride over: 0");
            s_Check(!SkiPartyRules.LiftCanReach(false, 60f, SkiPartyRules.RideLeft(ride, 0u, now)), W,
                    "an adopted rider on a 7200-frame ride counts the whole ride: no reach");
        }

        /// <summary>r9 review 2, r10: Close lift with a family in transit. The hold runs from the arrival at the new line and waits only for
        /// members that can still come in time (TimedPlace: ViaClosed). Before r10 it waited for every member, so a lost one always timed out.</summary>
        private static void R9Reroute()
        {
            const string W = "party/R9-REROUTE";
            uint at0 = 10_000u, cap = SkiPartyRules.RegroupMaxFrames;
            s_Check(SkiPartyRules.RerouteHolds(true, at0, at0) && SkiPartyRules.RerouteHolds(true, at0, at0 + cap - 1u), W, "holds inside the cap window");
            s_Check(!SkiPartyRules.RerouteHolds(true, at0, at0 + cap), W, "ends at the cap");
            s_Check(!SkiPartyRules.RerouteHolds(false, at0, at0), W, "no reroute: no hold");
            s_Check(SkiPartyRules.RerouteHolds(true, at0 + 5u, at0), W, "a stamp after now holds (wrap-safe): the members still walk");
            s_Check(SkiPartyRules.GateActOf(MemberPlace.SkiingFar) == GateAct.Drop && SkiPartyRules.GateActOf(MemberPlace.OtherLine) == GateAct.Drop &&
                    SkiPartyRules.GateActOf(MemberPlace.OnLift) == GateAct.Drop, W, "r10: no blanket wait, a member that cannot reach is dropped");
            s_Check(SkiPartyRules.GateActOf(MemberPlace.ViaClosed) == GateAct.Wait && SkiPartyRules.GateActOf(MemberPlace.HereLate) == GateAct.Drop, W,
                    "ViaClosed (in time over the closed line) waits, HereLate (ready after the cap) drops");
            s_Check(SkiPartyRules.GateActOf(MemberPlace.Gone) == GateAct.Leave && SkiPartyRules.GateActOf(MemberPlace.GoingHome) == GateAct.Ignore &&
                    SkiPartyRules.GateActOf(MemberPlace.ReadyHere) == GateAct.Ready, W, "gone, going home and ready act as before");
            // T351a (critique M1): a member on a lunch seat is AtLunch (ignored, never dropped, never a lap-away regroupUnreachable);
            // going home wins over it
            s_Check(SkiPartyRules.PlaceOf(false, true, false, false, false, false, 0f, false, atLunch: true) == MemberPlace.AtLunch &&
                    SkiPartyRules.GateActOf(MemberPlace.AtLunch) == GateAct.Ignore, W, "at lunch: AtLunch, ignored");
            s_Check(SkiPartyRules.PlaceOf(false, true, true, false, false, false, 0f, false, atLunch: true) == MemberPlace.GoingHome, W,
                    "at lunch and going home: GoingHome");
            s_Check(SkiPartyRules.PlaceOf(true, true, false, false, true, false, 0f, false, atLunch: true) == MemberPlace.ReadyHere, W,
                    "ready here wins over the lunch flag");
            // TimedPlace during a hold: only the three places that cannot reach directly are looked at again
            uint now = at0, dl = SkiPartyRules.WaitDeadline(now), walk = SkiLiftDayRules.WalkFrames(100f);
            s_Check(SkiPartyRules.TimedPlace(MemberPlace.OtherLine, 0u, now, dl, true, 0u, walk) == MemberPlace.ViaClosed, W,
                    "left in the closed line by the pass budget, 100 m walk: ViaClosed");
            s_Check(SkiPartyRules.TimedPlace(MemberPlace.OtherLine, 0u, now, dl, false, 0u, walk) == MemberPlace.OtherLine, W, "no hold: unchanged");
            s_Check(SkiPartyRules.TimedPlace(MemberPlace.OtherLine, 0u, now, dl, true, uint.MaxValue, walk) == MemberPlace.OtherLine, W,
                    "another line than the closed one (MaxValue): unchanged, dropped");
            s_Check(SkiPartyRules.TimedPlace(MemberPlace.SkiingNear, 0u, now, dl, true, 0u, walk) == MemberPlace.SkiingNear &&
                    SkiPartyRules.TimedPlace(MemberPlace.GoingHome, 0u, now, dl, true, 0u, walk) == MemberPlace.GoingHome &&
                    SkiPartyRules.TimedPlace(MemberPlace.Gone, 0u, now, dl, true, 0u, walk) == MemberPlace.Gone, W,
                    "near, going home and gone stay as they are");
            s_Check(SkiPartyRules.ViaClosedInTime(cap - walk, walk, now, dl) && !SkiPartyRules.ViaClosedInTime(cap - walk + 1u, walk, now, dl), W,
                    "to the closed line + walk must fit the deadline exactly");
            s_Check(!SkiPartyRules.ViaClosedInTime(uint.MaxValue - 1u, walk, now, dl), W, "a huge estimate does not wrap into 'in time'");
            s_Check(SkiPartyRules.LiftToLineFrames(100u, 60f) == 100u + SkiPartyRules.SkiFrames(60f) &&
                    SkiPartyRules.LiftToLineFrames(0u, float.NaN) == uint.MaxValue, W, "lift to line: ride left + ski down; unknown distance: never");
        }

        // ------------------------------------------------------------ r10 (test slot 4 E 5b)

        /// <summary>A replay of SkiRiderSystem.RegroupGate for one family (r10): WaitStart (the wait moves to a new station), TimedPlace per
        /// member, GatePlan, Regroup, and the counters. Stations are ints. NoteReroute mirrors SkiRiderSystem.NoteReroute.</summary>
        private sealed class Fam
        {
            public bool Waiting, Rerouted;
            public uint WaitSince, ReroutedAt, Walk;
            public int WaitAt, RerouteTo, HeldPeak;
            public int Held, Waits, Moved, Boards, RerouteBoards, Timeouts, Unreachable;

            public void NoteReroute(int to, uint walk, uint now)
            {
                uint arrive = now + walk;
                bool same = Rerouted && RerouteTo == to && SkiPartyRules.RerouteHolds(true, ReroutedAt, now);
                if (!same)
                    HeldPeak = 0;
                ReroutedAt = same && SkiLiftDayRules.AtOrAfter(ReroutedAt, arrive) ? ReroutedAt : arrive;
                Rerouted = true;
                RerouteTo = to;
                Walk = walk;
            }
        }

        private struct Mem
        {
            public MemberPlace At;
            public uint ReadyAt, ToClosed;

            public Mem(MemberPlace at, uint readyAt = 0u, uint toClosed = uint.MaxValue)
            {
                At = at;
                ReadyAt = readyAt;
                ToClosed = toClosed;
            }
        }

        private static RegroupDecision GateCall(Fam f, int station, IReadOnlyList<Mem> ms, uint now)
        {
            bool same = f.WaitAt == station;
            uint start = SkiPartyRules.WaitStart(f.Waiting, same, f.WaitSince, now);
            if (f.Waiting && !same)
            {
                f.WaitSince = start;
                f.WaitAt = station;
                if (f.Rerouted && f.RerouteTo == station)
                    f.Moved++;
            }
            uint deadline = SkiPartyRules.WaitDeadline(start);
            bool rerouteHere = f.RerouteTo == station && SkiPartyRules.RerouteHolds(f.Rerouted, f.ReroutedAt, now);
            bool hold = rerouteHere && f.Walk <= SkiPartyRules.RegroupMaxFrames;
            var at = new List<MemberPlace>();
            int held = 0;
            foreach (Mem m in ms)
            {
                uint toClosed = hold && SkiPartyRules.ViaClosedCandidate(m.At) ? m.ToClosed : uint.MaxValue;
                MemberPlace p = SkiPartyRules.TimedPlace(m.At, m.ReadyAt, now, deadline, hold, toClosed, f.Walk);
                if (p == MemberPlace.ViaClosed)
                    held++;
                at.Add(p);
            }
            if (held > f.HeldPeak)
            {
                f.Held += held - f.HeldPeak;
                f.HeldPeak = held;
            }
            var acts = new List<GateAct>();
            SkiPartyRules.GatePlan(at, acts, out int ready, out int wait, out int drop, out int leave);
            f.Unreachable += drop;
            if (at.Count - drop - leave < 2)
            {
                f.Waiting = false;   // RegroupGate: one member left, the party ends (a solo boards), no Regroup
                return RegroupDecision.Board;
            }
            RegroupDecision d = SkiPartyRules.Regroup(ready, wait, f.Waiting ? f.WaitSince : now, now, true);
            if (d == RegroupDecision.Board)
            {
                f.Boards++;
                if (rerouteHere)
                    f.RerouteBoards++;
                if (f.RerouteTo == station)
                    f.Rerouted = false;
                f.Waiting = false;
            }
            else if (d == RegroupDecision.Split)
            {
                f.Timeouts++;
                if (f.RerouteTo == station)
                    f.Rerouted = false;
                f.Waiting = false;
            }
            else if (!f.Waiting)
            {
                f.Waiting = true;
                f.WaitSince = now;
                f.WaitAt = station;
                f.Waits++;
            }
            return d;
        }

        private const int X = 1, Y = 2;   // the closed lift's station and the new one

        /// <summary>Slot 4 E 5b: 1 member waits in X's line, 3 ski down to it (they reach X 60, 120 and 240 frames after the closing); X closes
        /// at <paramref name="close"/>, all 4 walk <paramref name="m"/> meters to Y. Returns the family after the last gate call.</summary>
        private static Fam Slot4Family(float m, uint close, out RegroupDecision last, out uint lastAt)
        {
            uint walk = SkiLiftDayRules.WalkFrames(m);
            var f = new Fam();
            // before the closing: the member at X waits for the 3 skiing near (945 frames at the closing, as in the slot)
            var before = new[] { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.SkiingNear), new Mem(MemberPlace.SkiingNear), new Mem(MemberPlace.SkiingNear) };
            GateCall(f, X, before, close - 945u);
            // the closing: the line pass reroutes the member in line now, each skier when it reaches X's line
            uint[] atX = { 0u, 60u, 120u, 240u };
            var readyY = new uint[4];
            for (int i = 0; i < 4; i++)
            {
                f.NoteReroute(Y, walk, close + atX[i]);
                readyY[i] = close + atX[i] + walk;
            }
            // Y's gate runs when a member is ready there (BoardFrom): at each arrival
            last = RegroupDecision.Wait;
            lastAt = 0u;
            for (int k = 0; k < 4 && last == RegroupDecision.Wait; k++)
            {
                uint now = readyY[k];
                var ms = new List<Mem>();
                for (int i = 0; i < 4; i++)
                    ms.Add(SkiLiftDayRules.AtOrAfter(now, readyY[i]) ? new Mem(MemberPlace.ReadyHere) : new Mem(MemberPlace.HereNotReady, readyY[i]));
                last = GateCall(f, Y, ms, now);
                lastAt = now;
            }
            return f;
        }

        /// <summary>The cause, proved: the wait kept from the closed line meets the walk to the new one (r9 rules replayed). Then the
        /// r10 rule on the same timeline.</summary>
        private static void R10Cause()
        {
            const string W = "party/R10-CAUSE";
            uint cap = SkiPartyRules.RegroupMaxFrames, close = 100_000u, waitSince = close - 945u;
            uint walk = SkiLiftDayRules.WalkFrames(198f);
            s_Check(walk == 7114u && walk > cap, W, $"198 m walk = {walk} frames > cap {cap}");
            uint arrive = close + walk;
            // r9: Regroup with the closed line's WaitSince at the first arrival (1 ready, 3 still walking) -> Split at once
            s_Check(SkiPartyRules.Regroup(1, 3, waitSince, arrive, true) == RegroupDecision.Split, W,
                    "r9 rule: the wait from the closed line is past the cap at the first arrival -> split (timeouts +1, splits +3)");
            s_Check(!SkiPartyRules.RerouteHolds(true, close, arrive), W, "r9 rule: the hold stamped at the closing has run out by the arrival");
            // r10: the wait starts again at the new line
            uint start = SkiPartyRules.WaitStart(true, false, waitSince, arrive);
            s_Check(start == arrive && SkiPartyRules.Regroup(1, 3, start, arrive + 240u, true) == RegroupDecision.Wait, W,
                    "r10 rule: the wait counts from the first member ready at the new line -> wait for the 3");
            s_Check(SkiPartyRules.WaitStart(true, true, waitSince, arrive) == waitSince && SkiPartyRules.WaitStart(false, false, waitSince, arrive) == arrive, W,
                    "the same station keeps its start; no wait yet starts now");
        }

        /// <summary>A family rerouted by Close lift regroups at the new line for any walk (they walk together), and the counters count.</summary>
        private static void R10Reroute()
        {
            const string W = "party/R10-REROUTE";
            foreach (float m in new[] { 198f, 200f, 600f, SkiLiftDayRules.LiftReachM })
            {
                Fam f = Slot4Family(m, 100_000u, out RegroupDecision last, out uint lastAt);
                s_Check(last == RegroupDecision.Board && f.Timeouts == 0 && f.Unreachable == 0, W,
                        $"{m} m reroute: the 4 board together at the new line ({last}, timeouts {f.Timeouts}, unreachable {f.Unreachable})");
                s_Check(f.Waits == 1 && f.Moved == 1 && f.RerouteBoards == 1 && f.Held == 0, W,
                        $"{m} m: one wait (moved once), counted as a rerouted board; nobody needed the hold (all walked)");
            }
            // a member left in the closed line by the pass budget, 100 m reroute: held over the closed line, then boards with the family
            uint walk = SkiLiftDayRules.WalkFrames(100f), c = 200_000u;
            var g = new Fam();
            g.NoteReroute(Y, walk, c);
            uint t = c + walk;
            var ms = new List<Mem> { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.OtherLine, 0u, 300u) };
            s_Check(GateCall(g, Y, ms, t) == RegroupDecision.Wait && g.Held == 1 && g.Unreachable == 0, W,
                    "100 m: the member still in the closed line (300 frames + walk fits) is held: regroupRerouteHeld +1");
            s_Check(GateCall(g, Y, ms, t + 100u) == RegroupDecision.Wait && g.Held == 1, W, "the same member held again: counted once");
            ms[2] = new Mem(MemberPlace.HereNotReady, t + 300u + walk);
            s_Check(GateCall(g, Y, ms, t + 300u) == RegroupDecision.Wait, W, "rerouted, walking to the new line: wait");
            ms[2] = new Mem(MemberPlace.ReadyHere);
            s_Check(GateCall(g, Y, ms, t + 300u + walk) == RegroupDecision.Board && g.RerouteBoards == 1 && g.Timeouts == 0, W,
                    "all 3 ready: they board together (regroupRerouteBoards +1, no timeout)");
            // the hold is the new line's only
            var h = new Fam();
            h.NoteReroute(Y, walk, c);
            s_Check(GateCall(h, X + 10, new List<Mem> { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.OtherLine, 0u, 0u) }, t) ==
                    RegroupDecision.Board && h.Held == 0 && h.Unreachable == 1, W, "at another station the hold does not apply: dropped as before");
            // a new reroute counts its held members again
            g.NoteReroute(X + 20, walk, t + 20_000u);
            s_Check(g.HeldPeak == 0, W, "a new reroute (another line) starts the held count again");
        }

        /// <summary>A reroute too far to make in time splits cleanly: regroupUnreachable, not a timeout. The cap stays the guard.</summary>
        private static void R10Late()
        {
            const string W = "party/R10-LATE";
            uint cap = SkiPartyRules.RegroupMaxFrames;
            // 600 m: the 3 in line arrive; the 4th still skis 100 m to the closed lift. 100 m ski + 600 m walk > cap: dropped at once
            uint walk = SkiLiftDayRules.WalkFrames(600f), c = 300_000u, t = c + walk;
            var f = new Fam();
            f.NoteReroute(Y, walk, c);
            var ms = new List<Mem> { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.ReadyHere),
                                     new Mem(MemberPlace.SkiingFar, 0u, SkiPartyRules.SkiFrames(100f)) };
            s_Check(GateCall(f, Y, ms, t) == RegroupDecision.Board && f.Unreachable == 1 && f.Timeouts == 0 && f.Held == 0, W,
                    $"600 m: the 4th needs {SkiPartyRules.SkiFrames(100f) + walk} frames > cap {cap}: unreachable +1, the 3 board now, no timeout");
            // the same at 200 m: still over the cap (the walk alone is 7186 frames)
            uint w2 = SkiLiftDayRules.WalkFrames(200f);
            var g = new Fam();
            g.NoteReroute(Y, w2, c);
            ms[3] = new Mem(MemberPlace.SkiingFar, 0u, SkiPartyRules.SkiFrames(100f));
            s_Check(w2 > cap && GateCall(g, Y, ms, c + w2) == RegroupDecision.Board && g.Unreachable == 1 && g.Timeouts == 0, W,
                    "200 m: a member not yet at the closed lift when the first arrives cannot come in time: unreachable, no timeout");
            // a rerouted member that reached the closed line far behind the others: ready at the new line after the cap -> HereLate
            var h = new Fam();
            h.NoteReroute(Y, w2, c);
            uint first = c + w2, lateReady = first + cap + 1u;
            ms = new List<Mem> { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.HereNotReady, lateReady) };
            s_Check(GateCall(h, Y, ms, first) == RegroupDecision.Board && h.Unreachable == 1 && h.Timeouts == 0, W,
                    "a member ready 1 frame after the cap: HereLate, unreachable at once, no timeout");
            ms[1] = new Mem(MemberPlace.HereNotReady, first + cap);
            var k = new Fam();
            k.NoteReroute(Y, w2, c);
            s_Check(GateCall(k, Y, ms, first) == RegroupDecision.Wait && k.Unreachable == 0, W, "ready exactly at the cap: in time, wait");
            // the same rule without a reroute: a member on a hidden lap of this lift, ready after the cap (no timeout any more)
            var n = new Fam();
            s_Check(GateCall(n, X, new List<Mem> { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.HereNotReady, 50_000u + cap + 10u) }, 50_000u) ==
                    RegroupDecision.Board && n.Unreachable == 1 && n.Timeouts == 0, W, "no reroute: a member ready after the cap leaves at once");
            // a held member that never leaves the closed line is dropped once its walk no longer fits (never a wait past the cap)
            var q = new Fam();
            uint w1 = SkiLiftDayRules.WalkFrames(100f);
            q.NoteReroute(Y, w1, c);
            uint t1 = c + w1;
            var ms3 = new List<Mem> { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.OtherLine, 0u, 0u) };
            s_Check(GateCall(q, Y, ms3, t1) == RegroupDecision.Wait && q.Held == 1, W, "held at the arrival");
            s_Check(GateCall(q, Y, ms3, t1 + cap - w1) == RegroupDecision.Wait, W, "held while the walk still fits the deadline");
            s_Check(GateCall(q, Y, ms3, t1 + cap - w1 + 1u) == RegroupDecision.Board && q.Unreachable == 1 && q.Timeouts == 0, W,
                    "one frame later the walk no longer fits: unreachable, the 2 board, no timeout");
            // the guard: a member in the line, ready in time, that still is not ready at the cap (a power hold): split at the cap
            var u = new Fam();
            var ms4 = new List<Mem> { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.HereNotReady, 0u) };
            s_Check(GateCall(u, Y, ms4, 70_000u) == RegroupDecision.Wait && GateCall(u, Y, ms4, 70_000u + cap - 1u) == RegroupDecision.Wait, W,
                    "a member in the line but not allowed to board: wait up to the cap");
            s_Check(GateCall(u, Y, ms4, 70_000u + cap) == RegroupDecision.Split && u.Timeouts == 1, W,
                    "still not boarding at the cap: split (the guard; regroupTimeouts +1)");
            // the reroute ends with the boarding at the new line: a lap back there is an ordinary wait
            s_Check(!q.Rerouted, W, "boarded at the new line: the reroute stamp is cleared");
            // a walk over the cap: the hold is off at once (nobody can be waited for over the closed line)
            var v = new Fam();
            v.NoteReroute(Y, SkiLiftDayRules.WalkFrames(200f), c);
            s_Check(GateCall(v, Y, new List<Mem> { new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.ReadyHere), new Mem(MemberPlace.OtherLine, 0u, 0u) },
                    c + SkiLiftDayRules.WalkFrames(200f)) == RegroupDecision.Board && v.Held == 0 && v.Unreachable == 1, W,
                    "200 m walk: a member still in the closed line is unreachable at once");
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

        // PT-S: a family with a pet or with a member without a ski day. Every group of 1 to 5 members is split and the result walked through:
        // no skier keeps a group record, no pet and no staying follower loses its leader unless it can walk alone, nobody is in two places.
        private static void PtSSplit()
        {
            const string W = "party/PT-S";
            var skiers = new List<int>();
            PartySplit Of(params (bool IsPet, bool Skis)[] g) => SkiPartyRules.PlanSplit(g, skiers);
            (bool, bool) S = (false, true), N = (false, false), P = (true, false);
            s_Check(Of(S, S, S) == PartySplit.All && skiers.Count == 3, W, "all with a ski day: the whole group, as before");
            s_Check(Of(S, S, S, P) == PartySplit.Cut && skiers.Count == 2 && !skiers.Contains(0), W, "three and a dog: the leader goes in with the dog, two ski");
            s_Check(Of(S, P) == PartySplit.None && skiers.Count == 0, W, "one with a dog: nobody can hold the dog, both go in");
            s_Check(Of(S, S, N) == PartySplit.Dissolve && skiers.Count == 2 && skiers.Contains(0), W, "one without a ski day: the other two ski");
            s_Check(Of(N, S, N) == PartySplit.Cut && skiers.Count == 1 && skiers[0] == 1, W, "a leader without a ski day keeps the rest of its group");
            s_Check(Of(N, N, P) == PartySplit.None && Of(N, N) == PartySplit.None && Of() == PartySplit.None, W, "nobody with a ski day: nothing");
            int cases = 0, bad = 0;
            for (int n = 1; n <= 5; n++)
                for (int code = 0; code < (int)Math.Pow(3, n); code++)
                {
                    var g = new (bool IsPet, bool Skis)[n];
                    for (int i = 0, c = code; i < n; i++, c /= 3)
                        g[i] = c % 3 == 0 ? S : c % 3 == 1 ? N : P;
                    if (g[0].IsPet)
                        continue;   // GroupSystem.FindBestLeader: a human always leads
                    cases++;
                    PartySplit how = SkiPartyRules.PlanSplit(g, skiers);
                    for (int i = 0; i < n; i++)
                    {
                        bool skis = skiers.Contains(i);
                        bool grouped = how == PartySplit.None || (how == PartySplit.Cut && !skis);   // still in the game's group after the take
                        bool ok = !skis || (g[i].Skis && !g[i].IsPet && !grouped);
                        if (g[i].IsPet)
                            ok &= grouped && !skiers.Contains(0);   // the pet keeps a walking leader
                        if (how == PartySplit.Cut && i == 0)
                            ok &= !skis;
                        if (how == PartySplit.Dissolve)
                            ok &= skiers.Contains(0) && !g[i].IsPet;
                        if (!ok)
                            bad++;
                    }
                }
            s_Check(bad == 0 && cases == 242, W, $"{cases} groups of 1 to 5: nobody stranded ({bad} wrong)");
            string party = System.IO.File.ReadAllText("mod/SkiResortMod/Systems/SkiRiderSystem.Party.cs");
            s_Check(party.Contains("if (m_GroupSplit == PartySplit.Cut)") && party.Contains("CutFromGroups(m_SplitCuts);") && party.Contains("foreach (Entity m in m_SplitSkiers)\n            {") &&
                    party.Contains("if (!CanSeat(m))"), W, "TakeParty cuts, then seats only the skiers, each through CanSeat");
        }

        private static GroupMemberFacts Good(bool leader) => new GroupMemberFacts
        {
            Exists = true, Resident = true, HasGroupMember = !leader, FollowsLeader = !leader, HasTripSource = false, HasBuffer = leader,
        };

        private static void PtDDissolve()
        {
            PtSSplit();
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
