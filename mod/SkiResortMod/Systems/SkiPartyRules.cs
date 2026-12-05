// Pure rules of families on the lifts (T335, docs/research/1.1/T335-PLAN.md). A household that walks to its lodge as a vanilla group
// (GroupMember on the followers, a GroupCreature buffer on the leader) is a "group". At the arrival intercept the group is dissolved
// the way vanilla's GroupSystem.ComposeGroup dissolves a singleton (PlanDissolve; SkiRiderSystem.DissolveGroup applies it) and every member
// is seated as a solo rider; the family lives on as a memory-only "party" of ours (no saved data).
//   census     step 0: why a group walks on (PartySkip, FirstReason) and its size bin.
//   dissolve   all or nothing: every member is checked before any write (risk 1: a follower left with GroupMember next to a seated leader
//              boards our vehicle and the game exits); the leader buffer is cleared, never removed (risk 2: a saved follower whose leader
//              has no buffer is an unchecked index at load, GroupCreatureSystem.cs:34).
//   line       members stand together (LineOrder with the party key), board one carrier when they fit (PlanSeats), a party larger than
//              the carrier takes an empty carrier and the rest the next one, solos fill the seats a party leaves (a singles line).
//   regroup    a party boards when every member in custody is ready in this line, or after RegroupMaxFrames (then it splits for good).
//   skiing     party deadline, skill and speed are the members' minimum; one route pick per party and place (CacheHit).
//   load       parties are rebuilt from day riders of one household at one lodge (GroupByHousehold).
// tests/LiftBatch PartyTests (PT-1..PT-7, PT-D). Pure file: System and Unity.Mathematics only.

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why the arrival intercept passes over a walking group (T335 step 0). None: every member could be taken.</summary>
    public enum PartySkip : byte
    {
        None = 0,        // every member passes the intercept rules: the group could ride as a party
        Pet = 1,         // a member is no resident (a pet): vanilla deletes a leaderless pet at the lodge door, so v1 passes over
        Unclaimed = 2,   // a member is not a claimed skier of this lodge (a vanilla trip, another target)
        NotInReach = 3,  // a member does not walk near the lodge now (in a vehicle, hidden, another target, farther than the radius)
        Other = 4,       // no lift in reach, too late in the day, a broken group record, a member with TripSource
        Count = 5,
    }

    /// <summary>Where a party member is when its party could board (Regroup).</summary>
    public enum MemberAt : byte { ReadyHere = 0, Elsewhere = 1, Gone = 2 }

    /// <summary>The regroup answer for a party in a line.</summary>
    public enum RegroupDecision : byte { Board = 0, Wait = 1, Split = 2 }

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

    public static class SkiPartyRules
    {
        /// <summary>Group size bins of the census: 2, 3, 4, 5, 6 or more.</summary>
        public const int SizeBins = 5;

        /// <summary>A party waits in a line for its members at most this long, then the members there board and the party splits for
        /// good (owner call 5: half a game hour; SkiLiftDayRules.MinDayLeftFrames).</summary>
        public const uint RegroupMaxFrames = 5461u;

        /// <summary>A party's route pick at a top (or its decision at a run's end) holds for the other members this long: the same chair
        /// unloads in one pass, the next chair seconds later (about 68 s of sim time).</summary>
        public const uint CacheFrames = 4096u;

        /// <summary>The census bin of a group of <paramref name="size"/> creatures (the leader included): 0 for 2 (or fewer), 4 for 6+.</summary>
        public static int SizeBin(int size) => size <= 2 ? 0 : size >= 6 ? SizeBins - 1 : size - 2;

        /// <summary>The first reason in the census order (pet, unclaimed, not in reach, other) that holds; None when none does.</summary>
        public static PartySkip FirstReason(bool anyPet, bool anyUnclaimed, bool anyNotInReach, bool anyOther) =>
            anyPet ? PartySkip.Pet : anyUnclaimed ? PartySkip.Unclaimed : anyNotInReach ? PartySkip.NotInReach :
            anyOther ? PartySkip.Other : PartySkip.None;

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

        // ------------------------------------------------------------ regroup (PT-4)

        /// <summary>A party in a line: board when every member in custody is ready here; wait while some are elsewhere and the wait since
        /// <paramref name="waitSince"/> is under RegroupMaxFrames; after that the members here board and the party splits (Split). Gone
        /// members are dropped by the caller before (they no longer count). Nobody ready here: wait.</summary>
        public static RegroupDecision Regroup(int readyHere, int elsewhere, uint waitSince, uint now)
        {
            if (readyHere <= 0)
                return RegroupDecision.Wait;
            if (elsewhere <= 0)
                return RegroupDecision.Board;
            return (int)(now - waitSince) >= (int)RegroupMaxFrames ? RegroupDecision.Split : RegroupDecision.Wait;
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

        // ------------------------------------------------------------ the route cache (PT-5)

        /// <summary>A party's cached pick holds for another member at the same place (top station, or run for a decision) within CacheFrames.</summary>
        public static bool CacheHit(bool samePlace, uint cachedAt, uint now) =>
            samePlace && (int)(now - cachedAt) >= 0 && (int)(now - cachedAt) < (int)CacheFrames;

        // ------------------------------------------------------------ load (PT-6)

        /// <summary>Parties rebuilt at a load (no saved data): day riders of one household at one lodge form one party. Writes a party
        /// ordinal per rider into <paramref name="partyOut"/> (0 = none: not a day rider, or alone of its household at that lodge; 1.. per
        /// party in order of first member). Returns the parties formed.</summary>
        public static int GroupByHousehold(IReadOnlyList<(int Household, int Lodge, bool Day)> riders, int[] partyOut)
        {
            var count = new Dictionary<(int, int), int>();
            for (int i = 0; i < riders.Count; i++)
                if (riders[i].Day && riders[i].Household != 0)
                {
                    var k = (riders[i].Household, riders[i].Lodge);
                    count[k] = (count.TryGetValue(k, out int c) ? c : 0) + 1;
                }
            var ids = new Dictionary<(int, int), int>();
            int next = 0;
            for (int i = 0; i < riders.Count; i++)
            {
                partyOut[i] = 0;
                if (!riders[i].Day || riders[i].Household == 0)
                    continue;
                var k = (riders[i].Household, riders[i].Lodge);
                if (count[k] < 2)
                    continue;
                if (!ids.TryGetValue(k, out int id))
                    ids[k] = id = ++next;
                partyOut[i] = id;
            }
            return next;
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
