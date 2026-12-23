// The walk to the lodge door before a guest is taken in.
// - DR-1  the step rule (SkiLiftDayRules.DoorStepOf): door, arrived, stalled, left, and a walker still on its way
// - DR-2  a walk from the 60 m sighting to the building replayed at sim speeds 1 to 8 with every check phase: taken at the door, never
//         farther out, never after vanilla would have taken it inside; a hidden walk covers the route out of the door
// - DR-3  the detours: around the building the walker comes no closer for longer than the stall time, and is not taken
// - DR-4  the log's note on the stalled ones
// - DR-SRC  the wiring: the intercept watches, the door pass takes, both under one frame budget, a family by its leader, no save data
// Where-tags `door/DR-*`.

using System;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class DoorTests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Steps(check);
            Walks(check);
            Detours(check);
            Note(check);
            Sources(check);
        }

        /// <summary>One check of a walker on a straight line to the door: its place is its distance on the x axis.</summary>
        private static DoorStep Step(float lodge, float door, bool arrived, uint now, ref float2 mark, ref uint at, uint seen) =>
            SkiLiftDayRules.DoorStepOf(lodge, door, arrived, new float2(door < float.MaxValue ? door : lodge, 0f), seen, now, ref mark, ref at);

        private static void Steps(Func<bool, string, string, bool> check)
        {
            const string W = "door/DR-1";
            float2 mark = new float2(40f, 0f);
            uint at = uint.MaxValue - 100;   // across the frame counter's wrap
            uint now = at, seen = at;
            check(Step(55f, 40f, false, now, ref mark, ref at, seen) == DoorStep.Wait && mark.x == 40f, W, "seen at 55 m: it walks on");
            now += 200;
            check(Step(50f, 35f, false, now, ref mark, ref at, seen) == DoorStep.Wait && mark.x == 35f && at == now, W, "it moved: the mark and its frame move");
            uint stood = now;
            now = stood + SkiLiftDayRules.DoorStallFrames - 1;
            check(Step(50f, 34.8f, false, now, ref mark, ref at, seen) == DoorStep.Wait && at == stood, W, "0.2 m is no move, one frame short of the stall");
            check(Step(50f, 35f, false, now + 1, ref mark, ref at, seen) == DoorStep.Stalled, W, "stood for DoorStallFrames: taken where it is");
            check(Step(20f, SkiLiftDayRules.DoorRadiusM, false, now, ref mark, ref at, seen) == DoorStep.Door, W, "at the door");
            check(Step(59f, 45f, true, now, ref mark, ref at, seen) == DoorStep.Arrived, W, "inside by vanilla's rule: taken wherever it stands");
            check(Step(SkiLiftDayRules.InterceptRadiusM + 0.1f, 45f, false, now, ref mark, ref at, seen) == DoorStep.Left, W, "walked away again");
            check(Step(float.NaN, 45f, false, now, ref mark, ref at, seen) == DoorStep.Left, W, "no position: off the list");
            // a lodge with no door point: the walker is still taken where it stands in the end
            mark = new float2(50f, 0f);
            at = now = 1000;
            check(Step(50f, float.MaxValue, false, now, ref mark, ref at, now) == DoorStep.Wait &&
                  Step(10f, float.MaxValue, false, now + 1000, ref mark, ref at, now) == DoorStep.Wait &&
                  Step(10f, float.MaxValue, false, now + 1000 + SkiLiftDayRules.DoorStallFrames, ref mark, ref at, now) == DoorStep.Stalled, W, "no door point: it is taken where it stands");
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
                    float2 mark = new float2(55f, 0f);
                    uint markAt = 0;
                    bool taken = false;
                    int inside = 0;
                    uint end = (uint)Math.Ceiling(55f / perFrame);   // the path ends at the door point
                    for (uint f = (uint)phase; f <= end + 16; f += (uint)(CheckEvery * speed))   // vanilla removes an arrived walker 16 frames later
                    {
                        float left = Math.Max(0f, 55f - f * perFrame);
                        if (left <= SkiLiftDayRules.DoorRadiusM)
                            inside++;
                        DoorStep s = Step(5f + left, left, false, f, ref mark, ref markAt, 0u);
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

        private static void Detours(Func<bool, string, string, bool> check)
        {
            const string W = "door/DR-3";
            float perFrame = SkiLiftDayRules.WalkMps / SkiLiftDayRules.FramesPerSecond;
            // Seen behind a lodge 44 m wide and 24 m deep, its door in the middle of the front: along the back, down the side, to the door
            float2 door = new float2(0f, -12f);
            var path = new[] { new float2(0f, 14f), new float2(24f, 14f), new float2(24f, -14f), new float2(0f, -14f) };
            foreach (int step in new[] { 8, 16, 32, 64 })
            {
                float2 mark = path[0], at = path[0];
                uint markAt = 0u, noCloser = 0u, bestAt = 0u;
                float best = math.distance(path[0], door), left = float.NaN;
                DoorStep s = DoorStep.Wait;
                for (uint f = 0; f < SkiLiftDayRules.DoorWatchFrames && s == DoorStep.Wait; f += (uint)step)
                {
                    at = Along(path, f * perFrame);
                    left = math.distance(at, door);
                    if (left <= best - 0.5f)
                    {
                        best = left;
                        bestAt = f;
                    }
                    noCloser = math.max(noCloser, f - bestAt);
                    s = SkiLiftDayRules.DoorStepOf(math.length(at), left, false, at, 0u, f, ref mark, ref markAt);
                }
                check(noCloser > SkiLiftDayRules.DoorStallFrames, W, $"the detour is too short to prove anything ({noCloser} frames without getting closer)");
                check(s == DoorStep.Door, W, $"a walk around the building ends {s} {left:F1} m from the door (checked every {step} frames)");
            }
            // it never arrives and never stands: the watch ends
            float2 m = float2.zero;
            uint t = 0u, end = 0u;
            for (uint f = 0; end == 0u && f < 3u * SkiLiftDayRules.DoorWatchFrames; f += 64)
                if (SkiLiftDayRules.DoorStepOf(30f, 30f, false, new float2(f / 64 % 2 * 5f, 0f), 0u, f, ref m, ref t) == DoorStep.Stalled)
                    end = f;
            check(end >= SkiLiftDayRules.DoorWatchFrames && end < SkiLiftDayRules.DoorWatchFrames + 64u, W, $"a watch without an end ({end})");
        }

        private static float2 Along(float2[] path, float m)
        {
            for (int i = 1; i < path.Length; i++)
            {
                float leg = math.distance(path[i - 1], path[i]);
                if (m <= leg)
                    return math.lerp(path[i - 1], path[i], m / leg);
                m -= leg;
            }
            return path[path.Length - 1];
        }

        private static void Note(Func<bool, string, string, bool> check)
        {
            const string W = "door/DR-4";
            var l = new System.Collections.Generic.List<float3>();
            check(DoorStallNote.Text(l) == "", W, "nothing stalled: no text");
            for (int i = 0; i < 5; i++)
                l.Add(new float3(-243f, 2226f, 20f + i));
            for (int i = 0; i < 3; i++)
                l.Add(new float3(12f, 7f, 31f));
            l.Add(new float3(101f, 7f, 40f));
            l.Add(new float3(201f, 7f, float.MaxValue));
            check(DoorStallNote.Text(l) == "median 24 m from the door, most at 5x (-245, 2225), 3x (15, 5), 1x (105, 5)", W, DoorStallNote.Text(l));
            check(DoorStallNote.Text(new[] { new float3(1f, 1f, float.MaxValue) }) == "no door point, most at 1x (5, 5)", W, "a lodge without a door point");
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
            check(door.Contains("CreatureLaneFlags.WaitSignal") && Regex.IsMatch(door, @"step == DoorStep\.Stalled && [^\n]*WaitsOnTheWay\(c\)") &&
                  Regex.Matches(door, @"GetComponentData<HumanCurrentLane>").Count == 1, W, "a red light is no stall, asked only for a stalled walker");
            check(Regex.Matches(door, @"m_DoorWalkers\.RemoveAt\(").Count == 1 && door.Contains("m_DoorEnds[(int)DoorStep.Closed] += m_DoorWalkers.Count;") &&
                  Regex.Matches(door, @"m_DoorEnds\[\(int\)step\]\+\+;").Count == 2 && day.Contains("Append(DoorText())"), W,
                  "every watch ends in one counter, and the day line shows them");
            foreach (string end in new[] { "Door", "Arrived", "Stalled", "Left", "Gone", "Refused", "Closed" })
                check(Regex.Matches(door, @"\{m_DoorEnds\[\(int\)DoorStep\." + end + @"\]\}").Count == 2, W, end + " is missing in the log line or the dev read");
            check(!door.Contains("ISerializable") && day.Contains("ForgetDoor();"), W, "memory only, forgotten at a load");
        }
    }
}
