// Pure rules of families on the lifts. A household that walks to its lodge as a vanilla group
// (GroupMember on the followers, a GroupCreature buffer on the leader) is a "group". At the arrival intercept the group is dissolved
// the way vanilla's GroupSystem.ComposeGroup dissolves a singleton (PlanDissolve; SkiRiderSystem.DissolveGroup applies it) and every member
// is seated as a solo rider; the family lives on as a memory-only "party" of ours (no saved data).
//   census     step 0: why a group walks on (PartySkip, FirstReason) and its size bin.
//   dissolve   all or nothing: every member is checked before any write (risk 1: a follower left with GroupMember next to a seated leader
//              boards our vehicle and the game exits); the leader buffer is cleared, never removed (risk 2: a saved follower whose leader
//              has no buffer is an unchecked index at load, GroupCreatureSystem.cs:34).
//   line       members stand together (LineOrder with the party key), board one carrier when they fit (PlanSeats), a party larger than
//              the carrier takes an empty carrier and the rest the next one, solos fill the seats a party leaves (a singles line).
//   regroup    a party boards when every member in custody that can reach this line is ready in it, or after RegroupMaxFrames (then it
//              splits for good). A member that cannot reach the line soon (PlaceOf / CanReach: on this lift or a far one, in another line,
//              Skiing farther than ReachM) leaves the party at once: no wait for it, no timeout. A member on another
//              lift whose top is near and whose ride ends in time can reach (LiftCanReach). The wait counts from
//              the first member ready at this station (WaitStart: a Close lift reroute starts it again at the new line, after the walk);
//              a member here that is ready only after the cap leaves at once (HereLate); during a reroute hold the gate waits for a member
//              still on its way to the closed line only when it can walk here in time (ViaClosed, RerouteHolds). TimedPlace, then
//              GatePlan, is the one rule the gate applies.
//   skiing     party deadline, skill and speed are the members' minimum; one route pick per party and place (CacheHit).
//   load       parties are rebuilt only from day riders of one household at one lodge that can meet (GroupByHousehold, CanMeet: the same
//              carrier or line, or carriers of one lift within MeetM); a skier of the save joins its household at its next line when a
//              member can reach that line (Rejoin).
//   Off        families switched off (bridge rider parties): no wait, no rebuild, no rejoin.
// tests/LiftBatch PartyTests (PT-1..PT-7, PT-D, T350-*, R9-*). Pure file: System, Unity.Mathematics and SkiCarrierRules.SpeedMps only.

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why the arrival intercept passes over a walking group. None: every member could be taken.</summary>
    public enum PartySkip : byte
    {
        None = 0,        // every member passes the intercept rules: the group could ride as a party
        Pet = 1,         // a member is no resident (a pet): vanilla deletes a leaderless pet at the lodge door, and nobody else of the group can ski (PlanSplit)
        Unclaimed = 2,   // a member is not a claimed skier of this lodge (a vanilla trip, another target)
        NotInReach = 3,  // a member does not walk near the lodge now (in a vehicle, hidden, another target, farther than the radius)
        Other = 4,       // no lift in reach, too late in the day, a broken group record, a member with TripSource
        Count = 5,
    }

    /// <summary>Where a party member is when its party could board (Regroup).</summary>
    public enum MemberAt : byte { ReadyHere = 0, Elsewhere = 1, Gone = 2 }

    /// <summary>Where a party member is, seen from one lift line (PlaceOf). Only HereNotReady, SkiingNear and OnLiftNear can reach the
    /// line soon (CanReach). GoingHome holds nobody up. Gone left custody.</summary>
    public enum MemberPlace : byte
    {
        ReadyHere = 0,     // standing in this line, ready to board
        HereNotReady = 1,  // in this line (or its holding anchor), still walking or skiing down to it, or not allowed to board yet
        SkiingNear = 2,    // on a ski carrier within ReachM of this line
        SkiingFar = 3,     // on a ski carrier farther than ReachM: it cannot be here within the regroup cap
        OnLift = 4,        // on a lift carrier (chair, cabin, carriage) of this lift (a lap away) or of a lift too far (LiftCanReach)
        OtherLine = 5,     // in the line or holding anchor of another station
        GoingHome = 6,     // Leaving or HomeWait: holds nobody up
        Gone = 7,          // out of custody
        OnLiftNear = 8,    // on a carrier of another lift whose top is within ReachM and whose ride and ski down fit the cap (LiftCanReach)
        HereLate = 9,      // In this line, but ready only after the wait's cap (TimedPlace): it cannot board with the party
        ViaClosed = 10,    // Close lift: on its way to the closed line, then the walk here, in time for the wait (TimedPlace)
        AtLunch = 11,      // On a lodge's lunch seat: holds nobody up, never dropped (its family lunches as one, SkiLunchRules.PartySeats)
    }

    /// <summary>What the regroup gate does with one member (GatePlan). Ready: it boards now. Ignore: on its way home. Wait: the party
    /// waits for it (capped). Drop: it leaves the party now (no wait). Leave: it left custody.</summary>
    public enum GateAct : byte { Ready = 0, Ignore = 1, Wait = 2, Drop = 3, Leave = 4 }

    /// <summary>One day rider at a load, for the party rebuild (GroupByHousehold). Vehicle: the entity index of the carrier or line /
    /// holding anchor it sits on. OnCarrier: a lift carrier (false: an anchor). Shuttle: the tram (its two cabins pass each other).
    /// Pos: the carrier's position (meters).</summary>
    public struct LoadRider
    {
        public int Household, Lodge, Lift, Vehicle;
        public bool Day, OnCarrier, Shuttle;
        public float3 Pos;

        public LoadRider(int household, int lodge, int lift, bool day, int vehicle = 1, bool onCarrier = false, bool shuttle = false,
                         float3 pos = default)
        {
            Household = household;
            Lodge = lodge;
            Lift = lift;
            Day = day;
            Vehicle = vehicle;
            OnCarrier = onCarrier;
            Shuttle = shuttle;
            Pos = pos;
        }
    }

    /// <summary>The regroup answer for a party in a line.</summary>
    public enum RegroupDecision : byte { Board = 0, Wait = 1, Split = 2 }

    /// <summary>Who of its household a skier of the save finds in custody when it comes back into a line (Rejoin). ReturnedSkier: another
    /// skier of the save, back in a line. SaveRider: a member that was in a line or on a chair at the load (or one skiing now).</summary>
    public enum RejoinPartner : byte { None = 0, ReturnedSkier = 1, SaveRider = 2 }

    /// <summary>The rejoin answer: nothing, join the household's party, or form a new party with the partner.</summary>
    public enum RejoinAction : byte { None = 0, Join = 1, Form = 2 }

    /// <summary>Why a dissolve is refused (PlanDissolve). None: the plan is complete.</summary>
    public enum DissolveRefusal : byte { None = 0, TooFew = 1, Gone = 2, Pet = 3, BrokenRecord = 4, TripSource = 5, NoLeaderBuffer = 6 }

    /// <summary>One write of a dissolve. There is no "remove the leader buffer" op on purpose (risk 2).</summary>
    public enum DissolveOp : byte { RemoveGroupMember = 0, ResetPath = 1, ClearLeaderBuffer = 2 }

    /// <summary>What the dissolve needs to know about one group member (index 0 is the leader).</summary>
    public struct GroupMemberFacts
    {
        public bool Exists;          // live, not Deleted
        public bool Resident;        // a human resident (no pet)
        public bool HasGroupMember;  // carries GroupMember
        public bool FollowsLeader;   // its GroupMember.m_Leader is the leader
        public bool HasTripSource;   // GroupSystem would pair it again (TripSource lives until spawn)
        public bool HasBuffer;       // carries a GroupCreature buffer (the leader must)
    }

    /// <summary>How the skiers of a walking group leave it (SkiPartyRules.PlanSplit). None: nobody skis, or nobody can be taken without
    /// leaving a pet alone. All: the whole group skis. Dissolve: the leader skis, the others walk on alone to the same lodge. Cut: the
    /// leader walks on with its pets and with who does not ski, the skiing followers are cut out.</summary>
    public enum PartySplit : byte { None = 0, All = 1, Dissolve = 2, Cut = 3 }

    public static class SkiPartyRules
    {
        /// <summary>Which members of a walking group ski, and how they leave it. <paramref name="members"/>: index 0 is the leader; IsPet, or
        /// Skis = it has a ski day (or an outing) at the lodge. <paramref name="skiers"/> gets the indexes to take. The game deletes a pet
        /// that walks without a leader (PetAISystem.PathEndReached, 1.7.0f1) and never makes one a leader beside a human, so a group
        /// with a pet keeps its leader, who then goes in with it. A leader without a ski day keeps the rest of its group too. Without a
        /// pet a skiing leader leaves: a follower alone finds its own way like after the game's own RemoveGroupMember.</summary>
        public static PartySplit PlanSplit(IReadOnlyList<(bool IsPet, bool Skis)> members, List<int> skiers)
        {
            skiers.Clear();
            bool pet = false, stays = false;
            for (int i = 0; i < members.Count; i++)
            {
                pet |= members[i].IsPet;
                stays |= members[i].IsPet || !members[i].Skis;
            }
            bool leaderStays = pet || members.Count == 0 || !members[0].Skis;
            for (int i = leaderStays ? 1 : 0; i < members.Count; i++)
                if (members[i].Skis && !members[i].IsPet)
                    skiers.Add(i);
            return skiers.Count == 0 ? PartySplit.None : !stays ? PartySplit.All : leaderStays ? PartySplit.Cut : PartySplit.Dissolve;
        }

        /// <summary>Group size bins of the census: 2, 3, 4, 5, 6 or more.</summary>
        public const int SizeBins = 5;

        /// <summary>A party waits in a line for its members at most this long, then the members there board and the party splits for
        /// good (half a game hour; SkiLiftDayRules.MinDayLeftFrames).</summary>
        public const uint RegroupMaxFrames = 5461u;

        /// <summary>A party's route pick at a top (or its decision at a run's end) holds for the other members this long: the same chair
        /// unloads in one pass, the next chair seconds later (about 68 s of sim time).</summary>
        public const uint CacheFrames = 4096u;

        /// <summary>Two riders on carriers of one lift this close (meters) at a load can meet (CanMeet): the same carrier, or the next one or
        /// two of a party larger than a carrier (fixed grip chairs are 15 m = 6 s apart at 2.5 m/s, so 45 m is 18 s; detachable 30 m; a
        /// Gondola cabin seats a whole family). They reach the top well inside CacheFrames, so they take one route.</summary>
        public const float MeetM = 45f;

        /// <summary>A party member skiing this close (meters, flat) to a lift line can still join it before the regroup cap: a member one or two
        /// Chairs behind on the same run is 15-170 m back, and 300 m takes 54 s at the slowest pace (5.6 m/s), under the cap's 91 s.</summary>
        public const float ReachM = 300f;

        /// <summary>The census bin of a group of <paramref name="size"/> creatures (the leader included): 0 for 2 (or fewer), 4 for 6+.</summary>
        public static int SizeBin(int size) => size <= 2 ? 0 : size >= 6 ? SizeBins - 1 : size - 2;

        /// <summary>The first reason in the census order (pet, unclaimed, not in reach, other) that holds; None when none does.</summary>
        public static PartySkip FirstReason(bool anyPet, bool anyUnclaimed, bool anyNotInReach, bool anyOther) =>
            anyPet ? PartySkip.Pet : anyUnclaimed ? PartySkip.Unclaimed : anyNotInReach ? PartySkip.NotInReach :
            anyOther ? PartySkip.Other : PartySkip.None;

        // ------------------------------------------------------------ the group cut (SkiGroupCutSystem.cs)

        /// <summary>A creature sits in a vehicle a group member cannot board: vanilla boards the vehicle's controller when it has one
        /// (ResidentAISystem.cs:1392-1399, 1.7.0f1) and adds to its Passenger buffer with no HasBuffer check (:3984). Our custody vehicles
        /// (anchors, chairs, cabins, carriages, ski carriers) have no such buffer; every vanilla vehicle a group boards has one.</summary>
        public static bool Unboardable(bool inVehicle, bool vehicleHasPassengers, bool hasController, bool controllerHasPassengers) =>
            inVehicle && (!vehicleHasPassengers || (hasController && !controllerHasPassengers));

        /// <summary>A follower is cut from its walking group when it, or its leader, sits in an unboardable vehicle: a walking follower of
        /// a seated leader would board it (the crash), a seated follower of a walking leader would be walked out under custody (the
        /// stale lane entries). Any other group is vanilla's and is left alone.</summary>
        public static bool CutsFollower(bool followerUnboardable, bool leaderUnboardable) => followerUnboardable || leaderUnboardable;

        /// <summary>A cut follower's path is reset like vanilla's RemoveGroupMember (GroupSystem.cs:495-509) only when it walks: a seated
        /// follower keeps its path (custody owns it until the release resets the walker).</summary>
        public static bool CutResetsPath(bool followerInVehicle) => !followerInVehicle;

        /// <summary>The vehicle a creature sits in is gone (or goes this frame), or the controller that vanilla boards instead is
        /// (ResidentAISystem.cs:1392-1399, 1.7.0f1). A follower that boards it reads a destroyed entity: an access violation.</summary>
        public static bool VehicleGone(bool inVehicle, bool vehicleStands, bool hasController, bool controllerStands) =>
            inVehicle && (!vehicleStands || (hasController && !controllerStands));

        /// <summary>Who leaves the group when the leader's vehicle is gone: each resident that still walks. A follower already in a vehicle
        /// boards nothing, and a pet's boarding checks the Passenger buffer first (PetAISystem.TryEnterVehicle), so vanilla keeps both.</summary>
        public static bool CutsOnVehicleGone(bool leaderVehicleGone, bool followerIsResident, bool followerInVehicle) =>
            leaderVehicleGone && followerIsResident && !followerInVehicle;

        /// <summary>The log lines about removed vehicles in one game day; more are only counted.</summary>
        public const int GoneLinesPerDay = 5;

        /// <summary>True when a removed vehicle at <paramref name="frame"/> gets a line of its own (the first GoneLinesPerDay of its game
        /// day). <paramref name="day"/> and <paramref name="linesToday"/> are the caller's memory, 0 at load.</summary>
        public static bool GoneLogs(uint frame, ref uint day, ref int linesToday)
        {
            uint today = frame / 262144u;   // TimeSystem.kTicksPerDay
            if (today != day)
            {
                day = today;
                linesToday = 0;
            }
            if (linesToday >= GoneLinesPerDay)
                return false;
            linesToday++;
            return true;
        }

        // ------------------------------------------------------------ the dissolve (risks 1 and 2)

        /// <summary>The writes that dissolve a group, all or nothing: every member (index 0 = the leader) is checked first; any refusal leaves
        /// <paramref name="ops"/> empty. Else every follower loses GroupMember and gets its path reset (vanilla's RemoveGroupMember,
        /// GroupSystem.cs:495-509) and the leader's buffer is cleared once (never removed: a stray follower still finds a buffer at load).</summary>
        public static DissolveRefusal PlanDissolve(IReadOnlyList<GroupMemberFacts> members, List<(int Member, DissolveOp Op)> ops)
        {
            ops.Clear();
            if (members == null || members.Count < 2)
                return DissolveRefusal.TooFew;
            for (int i = 0; i < members.Count; i++)
            {
                GroupMemberFacts m = members[i];
                if (!m.Exists)
                    return DissolveRefusal.Gone;
                if (!m.Resident)
                    return DissolveRefusal.Pet;
                if (m.HasTripSource)
                    return DissolveRefusal.TripSource;
                if (i == 0 ? m.HasGroupMember : !m.HasGroupMember || !m.FollowsLeader)
                    return DissolveRefusal.BrokenRecord;
            }
            if (!members[0].HasBuffer)
                return DissolveRefusal.NoLeaderBuffer;
            for (int i = 1; i < members.Count; i++)
            {
                ops.Add((i, DissolveOp.RemoveGroupMember));
                ops.Add((i, DissolveOp.ResetPath));
            }
            ops.Add((0, DissolveOp.ClearLeaderBuffer));
            return DissolveRefusal.None;
        }

        // ------------------------------------------------------------ the line (PT-1, PT-2)

        /// <summary>The party key of the line order: the party's key index (its leader's entity index at the intercept) for a member, the
        /// rider's own index for a solo.</summary>
        public static int PartyKey(bool inParty, int partyKeyIndex, int ownIndex) => inParty ? partyKeyIndex : ownIndex;

        /// <summary>Line order with families (PT-1): holding riders first, then the frame the rider (for a member: its party's first member)
        /// reached the line (FIFO, wrap-safe), then the party key, then the rider's own index. A party with one ready frame and one key
        /// stands together. Negative: a boards before b.</summary>
        public static int LineOrder(bool holdingA, uint readyA, int keyA, int indexA, bool holdingB, uint readyB, int keyB, int indexB)
        {
            int c = SkiLiftDayRules.LineOrder(holdingA, readyA, 0, holdingB, readyB, 0);
            if (c != 0)
                return c;
            if (keyA != keyB)
                return keyA.CompareTo(keyB);
            return indexA.CompareTo(indexB);
        }

        /// <summary>Which riders board a carrier (PT-2). <paramref name="party"/> per rider in line order (0 = a solo), <paramref name="mayBoard"/>
        /// per rider (a party's regroup answer, the same for all its members). A solo boards while seats are free. A party boards whole
        /// when it fits the free seats; a party larger than a carrier takes an empty one (the rest keeps the head of the line); a party that
        /// does not fit the seats left waits and the solos behind it fill them (a singles line). Seats are taken in order (SeatOffset: side by
        /// side). Indices to board go to <paramref name="board"/>. Returns the free seats left.</summary>
        public static int PlanSeats(int used, int seats, IReadOnlyList<int> party, IReadOnlyList<bool> mayBoard, List<int> board)
        {
            board.Clear();
            int free = math.max(0, seats - used);
            bool empty = used <= 0;
            int n = party.Count;
            var visited = new bool[n];
            var block = new List<int>();
            for (int i = 0; i < n && free > 0; i++)
            {
                if (visited[i])
                    continue;
                visited[i] = true;
                int p = party[i];
                if (p == 0)
                {
                    if (mayBoard[i])
                    {
                        board.Add(i);
                        free--;
                        empty = false;
                    }
                    continue;
                }
                block.Clear();
                block.Add(i);
                for (int j = i + 1; j < n; j++)
                    if (!visited[j] && party[j] == p)
                    {
                        visited[j] = true;
                        block.Add(j);
                    }
                if (!mayBoard[i])
                    continue;   // regrouping: the solos behind it may board
                if (block.Count <= free)
                {
                    board.AddRange(block);
                    free -= block.Count;
                    empty = false;
                }
                else if (block.Count > seats && empty)
                {
                    for (int k = 0; k < free; k++)
                        board.Add(block[k]);
                    free = 0;   // the rest of the party keeps the head of the line for the next carrier
                }
                // else: it waits for a carrier with room (an empty one when it is larger than a carrier)
            }
            return free;
        }

        // ------------------------------------------------------------ party values (PT-3)

        /// <summary>The earlier of two deadlines (wrap-safe frame stamps): a party's deadline is its members' earliest.</summary>
        public static uint EarlierDeadline(uint a, uint b) => SkiLiftDayRules.AtOrAfter(a, b) ? b : a;

        /// <summary>A party's skill: its weakest member's (a kid's green wins).</summary>
        public static int MinSkill(int a, int b) => math.min(a, b);

        /// <summary>A member's speed on its line: its own, capped at the party's slowest (0 or less = no cap).</summary>
        public static float CapSpeed(float own, float partyMin) => partyMin > 0f ? math.min(own, partyMin) : own;

        // ------------------------------------------------------------ the way home after the last ride

        /// <summary>A family waiting at its base to
        /// go home (HomeWait) leaves together when nobody is elsewhere, after the regroup cap, or at once when the lift takes no riders (closed
        /// for the night, the season or by the player). A closed lift's line holds nobody: the members elsewhere go home on their own.</summary>
        public static bool HomeWaitEnds(int elsewhere, bool timedOut, bool liftTakesRiders) => elsewhere <= 0 || timedOut || !liftTakesRiders;

        /// <summary>A member whose run ends home at a base waits in that line for its family only while the lift takes riders. Else it
        /// goes home from the base at once (the caller's release, as for a skier in no family).</summary>
        public static bool HomeWaitInLine(bool liftTakesRiders) => liftTakesRiders;

        // ------------------------------------------------------------ regroup (PT-4)

        /// <summary>A party in a line: board when every member in custody is ready here; wait while some are elsewhere and the wait since
        /// <paramref name="waitSince"/> is under RegroupMaxFrames; after that the members here board and the party splits (Split). Gone
        /// members are dropped by the caller before (they no longer count). Nobody ready here: wait. Families switched off
        /// (<paramref name="partiesOn"/> false, bridge rider parties): board at once, never a wait or a timeout (the timeouts seen were all
        /// on parties a load had rebuilt before the switch).</summary>
        public static RegroupDecision Regroup(int readyHere, int elsewhere, uint waitSince, uint now, bool partiesOn)
        {
            if (!partiesOn)
                return RegroupDecision.Board;
            if (readyHere <= 0)
                return RegroupDecision.Wait;
            if (elsewhere <= 0)
                return RegroupDecision.Board;
            return (int)(now - waitSince) >= (int)RegroupMaxFrames ? RegroupDecision.Split : RegroupDecision.Wait;
        }

        /// <summary>The regroup wait one party waited for its members (the regroupWaitP95 sample): the frames since
        /// <paramref name="waitSince"/>, at most RegroupMaxFrames. At the cap the wait for the members ends (Split); the frames until the
        /// next boarding check finds a carrier are the line's carrier wait, the same for a solo, not the family's (a sample of 5484 = the
        /// cap + 23). A stale wait (the members waiting left the line and came back hours later) also counts as the cap; a stamp after
        /// <paramref name="now"/> counts 0 (wrap-safe).</summary>
        public static uint WaitSample(uint waitSince, uint now)
        {
            int d = (int)(now - waitSince);
            return d <= 0 ? 0u : math.min((uint)d, RegroupMaxFrames);
        }

        /// <summary>Counts the members by place (Regroup's inputs).</summary>
        public static void CountMembers(IReadOnlyList<MemberAt> at, out int readyHere, out int elsewhere, out int gone)
        {
            readyHere = elsewhere = gone = 0;
            foreach (MemberAt a in at)
            {
                if (a == MemberAt.ReadyHere) readyHere++;
                else if (a == MemberAt.Elsewhere) elsewhere++;
                else gone++;
            }
        }

        /// <summary>Where a party member is, seen from one lift line. <paramref name="readyHere"/>: it stands ready in
        /// this line. <paramref name="inTable"/>: a rider in the custody table; then <paramref name="goingHome"/> (Leaving or HomeWait),
        /// <paramref name="onLift"/> (on a lift carrier) and <paramref name="atThisLine"/> (in this station's line or holding anchor).
        /// Not in the table: <paramref name="onCustodyVehicle"/> (a ski carrier) at <paramref name="distM"/> from the line, else gone.
        /// <paramref name="atLunch"/>: in the table on a lunch seat: AtLunch (going home wins: the lunch then ends home).</summary>
        public static MemberPlace PlaceOf(bool readyHere, bool inTable, bool goingHome, bool onLift, bool atThisLine, bool onCustodyVehicle,
                                          float distM, bool liftCanReach = false, bool atLunch = false)
        {
            if (readyHere)
                return MemberPlace.ReadyHere;
            if (inTable)
            {
                if (goingHome)
                    return MemberPlace.GoingHome;
                if (atLunch)
                    return MemberPlace.AtLunch;
                if (onLift)
                    return liftCanReach ? MemberPlace.OnLiftNear : MemberPlace.OnLift;
                return atThisLine ? MemberPlace.HereNotReady : MemberPlace.OtherLine;
            }
            if (!onCustodyVehicle)
                return MemberPlace.Gone;
            return distM <= ReachM ? MemberPlace.SkiingNear : MemberPlace.SkiingFar;
        }

        /// <summary>A member at <paramref name="p"/> can reach the line before the regroup cap: in it but not ready yet, skiing near, or on
        /// another lift that ends near (LiftCanReach). The regroup waits only for these. A member on this lift is a whole lap away (ride up,
        /// ski down: far over the cap), one in another line boards there, one skiing far comes too late. After a
        /// reload, 8 of 12 waits ran to the cap on such members.</summary>
        public static bool CanReach(MemberPlace p) =>
            p == MemberPlace.HereNotReady || p == MemberPlace.SkiingNear || p == MemberPlace.OnLiftNear || p == MemberPlace.ViaClosed;

        /// <summary>Where a party's regroup wait at a line counts from: the old start while it waits at this
        /// station, else now. A wait that moves to another station (Close lift rerouted the members that waited) starts again at the first
        /// member ready there, so the walk between the lines never counts against the cap.</summary>
        public static uint WaitStart(bool waiting, bool sameStation, uint waitSince, uint now) =>
            waiting && sameStation ? waitSince : now;

        /// <summary>The last frame a member may arrive for the wait that started at <paramref name="waitStart"/> (the cap).</summary>
        public static uint WaitDeadline(uint waitStart) => waitStart + RegroupMaxFrames;

        /// <summary>Arrival frame <paramref name="arriveAt"/> is at or before <paramref name="deadline"/> (wrap-safe).</summary>
        public static bool InTime(uint arriveAt, uint deadline) => (int)(deadline - arriveAt) >= 0;

        /// <summary>A member still on its way to the closed line of a Close lift reroute (<paramref name="toClosedFrames"/> to get there,
        /// uint.MaxValue when it cannot) reaches the new line by <paramref name="deadline"/> after the walk of <paramref name="walkFrames"/>
        ///.</summary>
        public static bool ViaClosedInTime(uint toClosedFrames, uint walkFrames, uint now, uint deadline)
        {
            if (toClosedFrames == uint.MaxValue)
                return false;
            ulong need = (ulong)toClosedFrames + walkFrames;
            return need <= RegroupMaxFrames && InTime(now + (uint)need, deadline);
        }

        /// <summary>The places a Close lift hold looks at again (TimedPlace): those that cannot reach this line directly.</summary>
        public static bool ViaClosedCandidate(MemberPlace p) =>
            p == MemberPlace.OnLift || p == MemberPlace.OtherLine || p == MemberPlace.SkiingFar;

        /// <summary>The place with time. A member in this line whose ready frame <paramref name="readyAt"/> is after
        /// the wait's <paramref name="deadline"/> is HereLate: it cannot board with the party, so it leaves at once instead of a timeout.
        /// During a Close lift hold (<paramref name="hold"/>, this is the new line) a member that cannot reach directly (ViaClosedCandidate)
        /// but can reach the closed line and walk here in time is ViaClosed (the gate waits for it). Any other place stays.</summary>
        public static MemberPlace TimedPlace(MemberPlace p, uint readyAt, uint now, uint deadline, bool hold, uint toClosedFrames,
                                             uint walkFrames)
        {
            if (p == MemberPlace.HereNotReady)
                return InTime(readyAt, deadline) ? p : MemberPlace.HereLate;
            if (hold && ViaClosedCandidate(p) && ViaClosedInTime(toClosedFrames, walkFrames, now, deadline))
                return MemberPlace.ViaClosed;
            return p;
        }

        /// <summary>The frames to ski <paramref name="m"/> meters at the slowest pace (SkiCarrierRules.SpeedMps[0], 60 frames a second).</summary>
        public static uint SkiFrames(float m) => m <= 0f ? 0u : (uint)math.ceil(m / SkiCarrierRules.SpeedMps[0] * 60f);

        /// <summary>The frames left of a ride of <paramref name="rideFrames"/> that started at <paramref name="boardedAt"/>: the whole ride
        /// when the start is unknown (0, an adopted rider) or after <paramref name="now"/>, never below 0.</summary>
        public static uint RideLeft(uint rideFrames, uint boardedAt, uint now)
        {
            if (boardedAt == 0u)
                return rideFrames;
            int gone = (int)(now - boardedAt);
            if (gone <= 0)
                return rideFrames;
            return (uint)gone >= rideFrames ? 0u : rideFrames - (uint)gone;
        }

        /// <summary>A member on a lift carrier can reach this line before the regroup cap: its lift is not this line's lift,
        /// its top is within ReachM of this line (flat <paramref name="topToLineM"/>), and the ride left plus the ski down at the slowest pace
        /// fit RegroupMaxFrames. Example: a family of 4 on a fixed grip triple; the 3 on chair 1 ski a short connector to the next lift while
        /// member 4 is still on chair 2, 6 s behind. They wait and board together; this keeps that.</summary>
        public static bool LiftCanReach(bool sameLift, float topToLineM, uint rideLeftFrames)
        {
            if (sameLift || !(topToLineM <= ReachM))
                return false;
            return (ulong)rideLeftFrames + SkiFrames(topToLineM) <= RegroupMaxFrames;
        }

        /// <summary>The frames from a lift carrier to a line: the ride left plus the ski down from the top at the slowest pace
        /// (<paramref name="topToLineM"/> flat), uint.MaxValue for an unknown distance.</summary>
        public static uint LiftToLineFrames(uint rideLeftFrames, float topToLineM)
        {
            if (!(topToLineM >= 0f) || float.IsInfinity(topToLineM))
                return uint.MaxValue;
            ulong f = (ulong)rideLeftFrames + SkiFrames(topToLineM);
            return f >= uint.MaxValue ? uint.MaxValue : (uint)f;
        }

        /// <summary>A Close lift reroute of the party still holds: <paramref name="reroutedAt"/> is the arrival at the new
        /// line (the reroute frame plus the walk). From then on, for RegroupMaxFrames, the gate at the new line waits for a member still on
        /// its way to the closed line when it can walk here in time (TimedPlace: ViaClosed). A stamp after <paramref name="now"/> holds
        /// (wrap-safe): the members are still walking.</summary>
        public static bool RerouteHolds(bool rerouted, uint reroutedAt, uint now) =>
            rerouted && (int)(now - reroutedAt) < (int)RegroupMaxFrames;

        /// <summary>What the gate does with a member at <paramref name="p"/> (GatePlan): wait only for one that can reach (CanReach). A
        /// Close lift reroute does not wait for every member. It waits for the members TimedPlace finds in time (ViaClosed).</summary>
        public static GateAct GateActOf(MemberPlace p)
        {
            switch (p)
            {
                case MemberPlace.ReadyHere: return GateAct.Ready;
                case MemberPlace.GoingHome: return GateAct.Ignore;
                case MemberPlace.AtLunch: return GateAct.Ignore;
                case MemberPlace.Gone: return GateAct.Leave;
                default: return CanReach(p) ? GateAct.Wait : GateAct.Drop;
            }
        }

        /// <summary>The regroup gate's plan for one party: one act per member in <paramref name="acts"/> (GateActOf) and the
        /// counts. <paramref name="wait"/> is Regroup's "elsewhere". SkiRiderSystem.RegroupGate applies exactly this: Leave and Drop
        /// members leave the party, then Regroup decides with ready and wait.</summary>
        public static void GatePlan(IReadOnlyList<MemberPlace> at, List<GateAct> acts, out int ready, out int wait, out int drop,
                                    out int leave)
        {
            acts.Clear();
            ready = wait = drop = leave = 0;
            foreach (MemberPlace p in at)
            {
                GateAct a = GateActOf(p);
                acts.Add(a);
                if (a == GateAct.Ready) ready++;
                else if (a == GateAct.Wait) wait++;
                else if (a == GateAct.Drop) drop++;
                else if (a == GateAct.Leave) leave++;
            }
        }

        // ------------------------------------------------------------ the route cache (PT-5)

        /// <summary>A party's cached pick holds for another member at the same place (top station, or run for a decision) within CacheFrames.</summary>
        public static bool CacheHit(bool samePlace, uint cachedAt, uint now) =>
            samePlace && (int)(now - cachedAt) >= 0 && (int)(now - cachedAt) < (int)CacheFrames;

        // ------------------------------------------------------------ load (PT-6)

        /// <summary>Two day riders of one household, lodge and lift can meet after a load: they sit on the same carrier or anchor (one
        /// line), or on two carriers of a loop lift within MeetM (the next chair of a party larger than a carrier). A rider in a line and one
        /// on a chair never meet: the line boards, the chair is a lap ahead. The tram's two cabins pass each other: the same cabin only.</summary>
        public static bool CanMeet(in LoadRider a, in LoadRider b)
        {
            if (a.Vehicle == b.Vehicle)
                return true;
            return a.OnCarrier && b.OnCarrier && !a.Shuttle && !b.Shuttle && math.distance(a.Pos, b.Pos) <= MeetM;
        }

        /// <summary>Parties rebuilt at a load (no saved data): day riders of one household at one lodge on one lift that can meet (CanMeet,
        /// Linked in chains) form one party. A household on two lifts came separately, so it is no party. The same
        /// holds on one lift, where same-household solos sit on chairs minutes apart (9 "families" rebuilt where the save held 5 parties,
        /// 8 of 12 regroup waits ran to the cap). Only riders that were together at the save are a family again; a skier of the save still
        /// joins at its next line (Rejoin). Writes a party ordinal per rider into <paramref name="partyOut"/> (0 = none; 1.. per party in
        /// Order of first member). Returns the parties formed. Families switched off: none.</summary>
        public static int GroupByHousehold(IReadOnlyList<LoadRider> riders, int[] partyOut, bool partiesOn)
        {
            int n = riders.Count;
            for (int i = 0; i < n; i++)
                partyOut[i] = 0;
            if (!partiesOn)
                return 0;
            // union-find over the riders that can meet, inside one (household, lodge, lift)
            var root = new int[n];
            for (int i = 0; i < n; i++)
                root[i] = i;
            int Find(int x)
            {
                while (root[x] != x)
                    x = root[x] = root[root[x]];
                return x;
            }
            var byKey = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < n; i++)
            {
                LoadRider r = riders[i];
                if (!r.Day || r.Household == 0)
                    continue;
                var k = (r.Household, r.Lodge, r.Lift);
                if (!byKey.TryGetValue(k, out List<int> list))
                    byKey[k] = list = new List<int>(2);
                foreach (int j in list)
                    if (CanMeet(riders[i], riders[j]))
                    {
                        int a = Find(i), b = Find(j);
                        if (a != b)
                            root[a] = b;
                    }
                list.Add(i);
            }
            var size = new Dictionary<int, int>();
            foreach (List<int> list in byKey.Values)
                foreach (int i in list)
                {
                    int f = Find(i);
                    size[f] = (size.TryGetValue(f, out int c) ? c : 0) + 1;
                }
            var ids = new Dictionary<int, int>();
            int next = 0;
            for (int i = 0; i < n; i++)
            {
                LoadRider r = riders[i];
                if (!r.Day || r.Household == 0)
                    continue;
                int f = Find(i);
                if (size[f] < 2)
                    continue;
                if (!ids.TryGetValue(f, out int id))
                    ids[f] = id = ++next;
                partyOut[i] = id;
            }
            return next;
        }

        /// <summary>A skier on a run at the save comes back into a line: it joins its household's party at its lodge
        /// (<paramref name="partyAtLodge"/>), else forms one with <paramref name="partner"/>, another member of its household from the save
        /// still in custody with no party: a skier of the save back in a line, or a rider of the save. The caller passes
        /// only a party with a member and a partner that can reach this line (CanReach: in it, or skiing
        /// within ReachM); one on a chair or in another line made a wait that ran to the cap. Families off or household unknown: none.</summary>
        public static RejoinAction Rejoin(bool partiesOn, bool householdKnown, bool partyAtLodge, RejoinPartner partner)
        {
            if (!partiesOn || !householdKnown)
                return RejoinAction.None;
            if (partyAtLodge)
                return RejoinAction.Join;
            return partner != RejoinPartner.None ? RejoinAction.Form : RejoinAction.None;
        }

        // ------------------------------------------------------------ closing (PT-7)

        /// <summary>One decision per party in line: when any member's InLine says Leave (the party deadline is its earliest), the whole
        /// party leaves.</summary>
        public static LineExit PartyLineExit(IReadOnlyList<LineExit> members)
        {
            foreach (LineExit e in members)
                if (e == LineExit.Leave)
                    return LineExit.Leave;
            return LineExit.Stay;
        }
    }
}
