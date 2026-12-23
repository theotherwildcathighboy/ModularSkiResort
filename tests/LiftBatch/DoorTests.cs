// The walk to the lodge door before a guest is taken in.
// - DR-1  the step rule (SkiLiftDayRules.DoorStepOf): door, arrived, stalled, left, and a walker still on its way
// - DR-2  a walk from the 60 m sighting to the building replayed at sim speeds 1 to 8 with every check phase: taken at the door, never
//         farther out, never after vanilla would have taken it inside; a hidden walk covers the route out of the door
// - DR-SRC  the wiring: the intercept watches, the door pass takes, both under one frame budget, a family by its leader, no save data
// Where-tags `door/DR-*`.

using System;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class DoorTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Steps(check);
            Walks(check);
            Sources(check);
        }

        private static DoorStep Step(float lodge, float door, bool arrived, uint now, ref float best, ref uint at) =>
            SkiLiftDayRules.DoorStepOf(lodge, door, arrived, now, ref best, ref at);

        private static void Steps(Func<bool, string, string, bool> check)
        {
            const string W = "door/DR-1";
            float best = float.MaxValue;
            uint at = uint.MaxValue - 100;   // across the frame counter's wrap
            uint now = at;
            check(Step(55f, 40f, false, now, ref best, ref at) == DoorStep.Wait && best == 40f, W, "seen at 55 m: it walks on");
            now += 200;
            check(Step(50f, 35f, false, now, ref best, ref at) == DoorStep.Wait && best == 35f && at == now, W, "closer: the best and its frame move");
            uint stood = now;
            now = stood + SkiLiftDayRules.DoorStallFrames - 1;
            check(Step(50f, 34.8f, false, now, ref best, ref at) == DoorStep.Wait && at == stood, W, "0.2 m closer is no progress, one frame short of the stall");
            check(Step(50f, 35f, false, now + 1, ref best, ref at) == DoorStep.Stalled, W, "no progress for DoorStallFrames: taken where it is");
            check(Step(20f, SkiLiftDayRules.DoorRadiusM, false, now, ref best, ref at) == DoorStep.Door, W, "at the door");
            check(Step(59f, 45f, true, now, ref best, ref at) == DoorStep.Arrived, W, "inside by vanilla's rule: taken wherever it stands");
            check(Step(SkiLiftDayRules.InterceptRadiusM + 0.1f, 45f, false, now, ref best, ref at) == DoorStep.Left, W, "walked away again");
            check(Step(float.NaN, 45f, false, now, ref best, ref at) == DoorStep.Left, W, "no position: off the list");
            // a lodge with no door point: the walker is still taken in the end
            best = float.MaxValue;
            at = now = 1000;
            check(Step(50f, float.MaxValue, false, now, ref best, ref at) == DoorStep.Wait &&
                  Step(10f, float.MaxValue, false, now + SkiLiftDayRules.DoorStallFrames, ref best, ref at) == DoorStep.Stalled, W, "no door point: the stall takes it");
        }

        private static void Walks(Func<bool, string, string, bool> check)
        {
            const string W = "door/DR-2";
            const int CheckEvery = 8;   // render frames (SkiRiderSystem.ProximityEvery, pinned in DR-SRC)
            float perFrame = SkiLiftDayRules.WalkMps / SkiLiftDayRules.FramesPerSecond;
            float farthest = 0f;
            int missed = 0, walks = 0, fewest = int.MaxValue;
            foreach (int speed in new[] { 1, 2, 4, 8 })
                for (int phase = 0; phase < CheckEvery * speed; phase++)
                {
                    walks++;
                    float best = float.MaxValue;
                    uint bestAt = 0;
                    bool taken = false;
                    int inside = 0;
                    uint end = (uint)Math.Ceiling(55f / perFrame);   // the path ends at the door point
                    for (uint f = (uint)phase; f <= end + 16; f += (uint)(CheckEvery * speed))   // vanilla removes an arrived walker 16 frames later
                    {
                        float left = Math.Max(0f, 55f - f * perFrame);
                        if (left <= SkiLiftDayRules.DoorRadiusM)
                            inside++;
                        DoorStep s = Step(5f + left, left, false, f, ref best, ref bestAt);
                        if (s == DoorStep.Wait || taken)
                            continue;
                        taken = true;
                        farthest = Math.Max(farthest, left);
                    }
                    if (!taken)
                        missed++;
                    fewest = Math.Min(fewest, inside);
                }
            check(missed == 0 && farthest <= SkiLiftDayRules.DoorRadiusM, W, $"{walks} walks: {missed} missed, taken {farthest:F1} m from the door at most (60 m before)");
            check(fewest >= 3, W, $"at least {fewest} checks fall inside the door radius at sim speed 8: one late frame loses nobody");

            uint straight = SkiLiftDayRules.WalkFrames(50f);
            check(!BootWalkRules.TimingOk(BootWalkRules.WalkFrames(70f), straight), W, "the straight walk alone would refuse to show a 70 m route");
            uint hidden = BootWalkRules.HiddenFor(straight, 70f);
            check(BootWalkRules.TimingOk(BootWalkRules.WalkFrames(70f), hidden) && BootWalkRules.InsideFrames(hidden, BootWalkRules.WalkFrames(70f)) == 0u, W,
                  "taken at the door, the guest comes out again at once and is seen walking the route");
            check(BootWalkRules.HiddenFor(straight, -1f) == straight && BootWalkRules.HiddenFor(straight, 30f) == straight, W, "no route, or a shorter one: the straight walk");
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "door/DR-SRC";
            string day = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Day.cs")), door = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Door.cs")),
                   party = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Party.cs")), outings = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Outings.cs")),
                   rider = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.cs"));
            check(rider.Contains("private const int ProximityEvery = 8;") && day.Contains("m_Frame % ProximityEvery == 0 && m_DoorWalkers.Count > 0"), W,
                  "the door pass runs on Proximity's frames, only while someone is on the way");
            int watch = day.IndexOf("if (WatchToDoor(creature, citizen, lodge, at, toLodge", StringComparison.Ordinal), take = day.IndexOf("if (TakeSolo(creature, citizen", StringComparison.Ordinal);
            check(watch > 0 && take > watch && outings.Contains("if (!group && WatchToDoor(creature, citizen, lodge, at, toLodge") &&
                  party.Contains("m_PartiesOn && FamilyWalksOn(leader, lodge, deadline, now)"), W, "a claimed skier, a sightseeing tourist and a family all walk on to the door first");
            check(Regex.Matches(day + door, @"TakeBudgetStart\(out bool moved\)").Count == 3 && Regex.Matches(door, @"SkiLiftDayRules\.InterceptGoesOn\(").Count == 2, W,
                  "one frame budget for the door pass and the intercept (two callers, one definition)");
            check(!Regex.IsMatch(door, @"CompleteDependency|CompleteAllJobs|\.Complete\(\)|ToEntityArray|ToComponentDataArray"), W, "no sync of its own");
            check(!door.Contains("ISerializable") && day.Contains("ForgetDoor();"), W, "memory only, forgotten at a load");
        }
    }
}
