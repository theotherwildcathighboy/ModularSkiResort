// Pure rules of families on the lifts (T335, docs/research/1.1/T335-PLAN.md). A household that walks to its lodge as a vanilla group
// (GroupMember on the followers, a GroupCreature buffer on the leader) is a "group". Step 0 counts the groups the arrival intercept meets
// and why each one walks on (the census, SkiRiderSystem.Party.cs).
// Pure file: System and Unity.Mathematics only (Burst-safe).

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

    public static class SkiPartyRules
    {
        /// <summary>Group size bins of the census: 2, 3, 4, 5, 6 or more.</summary>
        public const int SizeBins = 5;

        /// <summary>The census bin of a group of <paramref name="size"/> creatures (the leader included): 0 for 2 (or fewer), 4 for 6+.</summary>
        public static int SizeBin(int size) => size <= 2 ? 0 : size >= 6 ? SizeBins - 1 : size - 2;

        /// <summary>The first reason in the census order (pet, unclaimed, not in reach, other) that holds; None when none does.</summary>
        public static PartySkip FirstReason(bool anyPet, bool anyUnclaimed, bool anyNotInReach, bool anyOther) =>
            anyPet ? PartySkip.Pet : anyUnclaimed ? PartySkip.Unclaimed : anyNotInReach ? PartySkip.NotInReach :
            anyOther ? PartySkip.Other : PartySkip.None;
    }
}
