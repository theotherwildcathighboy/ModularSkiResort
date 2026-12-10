// r88, the r87 check: the first family take of the process and the first ski-day passes of the process.
// - TK88-1 the take's archetype chain (SkiCarrierRules.TakeArchetypeChain): a leader and a follower of a walking group, the sets in the
//          order the take writes them (out of the group, grounded off, seat on, hidden, the update tags off), distinct, the own set out
// - TK88-2 the op count: the archetypes a first family take (a leader and two followers) made on its frame before r88, and after r88
//          (all of them made on the loading screen)
// - TK88-3 the chain mirrors the code: Board's two changes from the same type arrays, Hide's Unspawned, DissolveGroup's GroupMember, the
//          warm at OnGameLoadingComplete with the same types, the first family's line written after the frame's timer
// - SD88   the ski-day pass's warm walk (started at the Game-mode preload, noted at the first pass with work, its line after the timer)
//          and the slowest pass's steps in the [cost] line
// Where-tags `take/TK88-*`, `r88/SD88`.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class R88Tests
    {
        public static readonly List<string> Report = new List<string>();
        private const string Dir = "mod/SkiResortMod/Systems";

        // the component types as numbers: a walking resident creature and the take's sets
        private const int Resident = 1, Lane = 2, Moving = 3, Frame = 4, Navigation = 5, Transform = 6, Prefab = 7, GroupMember = 40, GroupCreature = 41;
        private static readonly int[] Grounded = { Moving, Frame, Navigation, Lane };
        private static readonly int[] Seat = { 10, 11, 12, 20, 21 };   // CurrentVehicle, Relative, RidePassengerAnimation, Updated, BatchesUpdated
        private const int Hidden = 30;
        private static readonly int[] Cleared = { 20, 21 };

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            Chain(check);
            OpCount(check);
            Sources(check);
            DaySources(check);
        }

        private static string Key(IEnumerable<int> set) => string.Join(",", set.OrderBy(x => x));

        private static List<List<int>> ChainOf(int[] walker) =>
            SkiCarrierRules.TakeArchetypeChain(walker, x => x, GroupMember, Grounded, Seat, Hidden, Cleared);

        // TK88-1
        private static void Chain(Func<bool, string, string, bool> check)
        {
            const string W = "take/TK88-1";
            int[] leader = { Resident, Lane, Moving, Frame, Navigation, Transform, Prefab, GroupCreature };
            List<List<int>> l = ChainOf(leader);
            string[] lk = l.Select(Key).ToArray();
            check(lk.Length == 4, W, $"a leader passes through 4 sets (grounded off, seat on, hidden, tags off): {lk.Length}");
            check(lk.Length == 4 && lk[0] == "1,6,7,41" && lk[1] == "1,6,7,10,11,12,20,21,41" && lk[2] == "1,6,7,10,11,12,20,21,30,41" &&
                  lk[3] == "1,6,7,10,11,12,30,41", W, "the leader's sets in the take's order: " + string.Join(" | ", lk));
            int[] follower = { Resident, Lane, Moving, Frame, Navigation, Transform, Prefab, GroupMember };
            List<List<int>> f = ChainOf(follower);
            string[] fk = f.Select(Key).ToArray();
            check(fk.Length == 9, W, $"a follower: its own chain (a member the dissolve refused walks on) and the chain out of the group: {fk.Length} sets");
            check(fk.Contains("1,2,3,4,5,6,7") && fk.Contains("1,6,7,10,11,12,30") && fk.Contains("1,6,7,10,11,12,30,40"), W,
                  "the follower out of its group, its hidden seat set, and the same with the group kept");
            check(!fk.Contains(Key(follower)) && !lk.Contains(Key(leader)), W, "the walker's own set is never asked (it exists)");
            check(fk.Distinct().Count() == fk.Length, W, "distinct sets");
            // a walker with none of the grounded set (never on a lane): Board removes nothing, the seat set still comes on
            List<List<int>> bare = ChainOf(new[] { Resident, Transform });
            check(bare.Count == 3 && Key(bare[0]) == "1,6,10,11,12,20,21", W, "no grounded types: the seat, hidden and tag sets only");
        }

        // TK88-2
        private static void OpCount(Func<bool, string, string, bool> check)
        {
            const string W = "take/TK88-2";
            int[] leader = { Resident, Lane, Moving, Frame, Navigation, Transform, Prefab, GroupCreature };
            int[] follower = { Resident, Lane, Moving, Frame, Navigation, Transform, Prefab, GroupMember };
            int[] solo = { Resident, Lane, Moving, Frame, Navigation, Transform, Prefab };
            // the world at the take before r88: the walkers' own sets only (a solo walker exists: the follower out of its group is one)
            var world = new HashSet<string> { Key(leader), Key(follower), Key(solo) };
            // the family take on its frame: the follower leaves its group, then each member is boarded and hidden (the tags come off
            // later in the frame, in vanilla's cleanup)
            int made = 0;
            void Step(IEnumerable<int> set)
            {
                if (world.Add(Key(set)))
                    made++;
            }
            foreach (int[] member in new[] { leader, follower, follower })
            {
                int[] start = member.Contains(GroupMember) ? member.Where(t => t != GroupMember).ToArray() : member;
                Step(start);
                int[] off = start.Where(t => !Grounded.Contains(t)).ToArray();
                Step(off);
                int[] seated = off.Concat(Seat).Distinct().ToArray();
                Step(seated);
                Step(seated.Concat(new[] { Hidden }));
            }
            check(made == 6, W, $"before r88 the first family take of the process made {made} archetypes on its frame (3 per distinct start)");
            // after r88: the load made every set of each walker archetype's chain
            var loaded = new HashSet<string> { Key(leader), Key(follower), Key(solo) };
            foreach (int[] a in new[] { leader, follower, solo })
                foreach (List<int> set in ChainOf(a))
                    loaded.Add(Key(set));
            int after = 0;
            foreach (int[] member in new[] { leader, follower, follower })
            {
                int[] start = member.Contains(GroupMember) ? member.Where(t => t != GroupMember).ToArray() : member;
                int[] off = start.Where(t => !Grounded.Contains(t)).ToArray();
                int[] seated = off.Concat(Seat).Distinct().ToArray();
                foreach (IEnumerable<int> s in new IEnumerable<int>[] { start, off, seated, seated.Concat(new[] { Hidden }) })
                    if (!loaded.Contains(Key(s)))
                        after++;
            }
            check(after == 0, W, $"after r88 the same take makes {after} archetypes on its frame");
            Report.Add($"TK88-2 the first family take of the process (a leader and 2 followers): {made} new archetypes on the take's frame before r88, " +
                       $"{after} after (made on the loading screen); the r87 take: 6.52 ms with boardings 3 in 1.52 ms");
        }

        private static string Body(string text, string signature)
        {
            int i = text.IndexOf(signature, StringComparison.Ordinal);
            if (i < 0)
                return "";
            int open = text.IndexOf('{', i), depth = 0;
            for (int k = open; k < text.Length; k++)
            {
                if (text[k] == '{')
                    depth++;
                else if (text[k] == '}' && --depth == 0)
                    return text.Substring(open, k - open + 1);
            }
            return "";
        }

        // TK88-3
        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "take/TK88-3";
            string rs = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.cs")), day = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Day.cs"));
            string warm = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.TakeWarm.cs")), party = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Party.cs"));
            string group = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Group.cs"));
            string board = Body(rs, "private void Board(Rider r, Entity vehicle, float3 offset, ActivityType activity)");
            int rem = board.IndexOf("em.RemoveComponent(c, m_Grounded)", StringComparison.Ordinal), add = board.IndexOf("em.AddComponent(c, m_SeatSet)", StringComparison.Ordinal);
            check(rem >= 0 && add > rem, W, "Board: the grounded set off, then the seat set on (the chain's order)");
            check(rs.Contains("m_Grounded = new ComponentTypeSet(m_GroundedTypes)") && rs.Contains("m_SeatSet = new ComponentTypeSet(m_SeatTypes)"), W,
                  "Board's sets and the warm's chain read the same type arrays");
            check(Body(day, "private void Hide(Rider r)").Contains("em.AddComponent<Unspawned>(r.Body)"), W, "Hide adds Unspawned (the chain's hidden set)");
            check(Body(group, "DissolveRefusal DissolveGroup(").Contains("em.RemoveComponent<GroupMember>(m)"), W, "the dissolve removes GroupMember");
            check(warm.Contains("ComponentType.ReadWrite<GroupMember>()") && warm.Contains("ComponentType.ReadWrite<Unspawned>()") &&
                  warm.Contains("ComponentType.ReadWrite<Updated>(), ComponentType.ReadWrite<BatchesUpdated>()") &&
                  warm.Contains("m_GroundedTypes,") && warm.Contains("m_SeatTypes, hidden, cleared"), W, "the warm asks the chain with the take's own types");
            string loading = Body(rs, "protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)");
            check(loading.Contains("WarmTakeArchetypes()"), W, "the warm runs at OnGameLoadingComplete (the loading screen)");
            check(warm.Contains("SkiCarrierSystem.NativeArchetypeOverload()") && warm.Contains("catch (Exception e)"), W,
                  "the r84 CreateArchetype overload, inside a catch (a failure leaves the take as before)");
            string take = Body(party, "private bool TakeParty(");
            check(take.Contains("m_FirstPartyLine = ") && !take.Contains("Mod.Log.Info($\"Riders [party]: first family"), W,
                  "TakeParty keeps the first family's line for after the timer (the take's own cost holds no log write)");
            string update = Body(rs, "protected override void OnUpdate()");
            int end = update.IndexOf("m_Sections.End(", StringComparison.Ordinal), flush = update.IndexOf("FlushTakeLines()", StringComparison.Ordinal);
            check(end >= 0 && flush > end, W, "the first family's line is written after the frame's timer");
        }

        // SD88
        private static void DaySources(Func<bool, string, string, bool> check)
        {
            const string W = "r88/SD88";
            string sys = File.ReadAllText(Path.Combine(Dir, "SkiDaySystem.cs")), warm = File.ReadAllText(Path.Combine(Dir, "SkiDaySystem.Warm.cs"));
            string preload = Body(sys, "protected override void OnGamePreload(Purpose purpose, GameMode mode)");
            check(preload.Contains("if (mode == GameMode.Game)") && preload.Contains("StartWarm()"), W, "the walk starts at the Game-mode preload");
            check(warm.Contains("SkiWarmUp.Run(WarmRoots, null)") && warm.Contains("typeof(SkiDaySystem)") && warm.Contains("Task.Run("), W,
                  "the walk compiles SkiDaySystem's call tree on a worker");
            string update = Body(sys, "protected override void OnUpdate()");
            int note = update.IndexOf("NoteWarmAtPass()", StringComparison.Ordinal), sched = update.IndexOf("Schedule(work, timed)", StringComparison.Ordinal);
            int record = update.IndexOf("RecordCost(", StringComparison.Ordinal), flush = update.IndexOf("FlushWarmLine()", StringComparison.Ordinal);
            check(note >= 0 && sched > note, W, "noted before the first pass's schedule");
            check(record >= 0 && flush > record, W, "the warm line after the pass's timer");
            check(sys.Contains("SlowestStepsText()") && sys.Contains("NoteSlowestSteps(t0)"), W, "the [cost] line names the slowest pass's steps");
            int steps = 0;
            for (int i = 0; i < 6; i++)
                if (update.Contains($"m_StepAt[{i}] = "))
                    steps++;
            check(steps == 6, W, $"the step clock has its 6 marks in the pass ({steps})");
        }
    }
}
