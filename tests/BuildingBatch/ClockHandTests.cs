// ClockHandRules: the clock hands that follow the game clock. Test groups:
// - CH1: the clock rule at the sample times (03:00, 10:10, 16:45) and at midnight / noon (the rest pose, 12:00)
// - CH2: what the engine draws with our speeds (timeOfDay x turns per day) equals the clock rule at every minute of the day
// - CH3: the hand bone names (ClockHour<k>, ClockMinute<k>) and nothing else
// - CH4: the bone check (type 26, speed 2 / 24; a negated speed is "counterclockwise")
// - CH5: the once-per-load line and its problem rule
// - CH6: the twins agree: assets/blender/clock_hands.py writes the same names, speeds and type; BoneRetrofitSystem lists both clocks
// - CH7: the mirror: both clock prefabs are BuildingPrefabs that use electricity (the hands stop without power, as the human-eye list says)
// - CH8: clockwise from the front: RotateY(+a) about a bone whose +Y points at the viewer turns 12 toward 3 (Unity, left-handed)
// Oracles are literal values.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;
using C = SkiResortMod.Systems.ClockHandRules;

namespace BuildingBatch
{
    internal static class ClockHandTests
    {
        private static bool Near(float a, float b, float tol = 1e-3f)
        {
            float d = Math.Abs(a - b) % 360f;
            return Math.Min(d, 360f - d) <= tol;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            // CH1: the rule
            var a = C.HandAngles(3, 0);
            check(Near(a.Hour, 90f) && Near(a.Minute, 0f), "CH1", $"03:00 = hour 90, minute 0 (got {a.Hour}, {a.Minute})");
            a = C.HandAngles(10, 10);
            check(Near(a.Hour, 305f) && Near(a.Minute, 60f), "CH1b", $"10:10 = hour 305, minute 60 (got {a.Hour}, {a.Minute})");
            a = C.HandAngles(16, 45);
            check(Near(a.Hour, 142.5f) && Near(a.Minute, 270f), "CH1c", $"16:45 = hour 142.5, minute 270 on a 12-hour face (got {a.Hour}, {a.Minute})");
            var m0 = C.HandAngles(0, 0);
            var n0 = C.HandAngles(12, 0);
            check(Near(m0.Hour, 0f) && Near(m0.Minute, 0f) && Near(n0.Hour, 0f) && Near(n0.Minute, 0f), "CH1d",
                  "midnight and noon are the rest pose (both hands at 12)");
            a = C.HandAngles(23, 59);
            check(Near(a.Hour, 359.5f) && Near(a.Minute, 354f), "CH1e", $"23:59 = hour 359.5, minute 354 (got {a.Hour}, {a.Minute})");

            // CH2: the engine with our speeds draws the rule at every minute
            int bad = 0;
            string first = null;
            for (int t = 0; t < 1440; t++)
            {
                var r = C.HandAngles(t / 60, t % 60);
                var e = C.EngineAngles(t / 1440.0);
                if (!Near(r.Hour, e.Hour, 0.01f) || !Near(r.Minute, e.Minute, 0.01f))
                {
                    bad++;
                    first ??= $"{t / 60:D2}:{t % 60:D2} rule {r.Hour}/{r.Minute} engine {e.Hour}/{e.Minute}";
                }
            }
            check(bad == 0, "CH2", $"timeOfDay x (2, 24) turns = the clock rule at all 1440 minutes ({bad} off; first {first ?? "none"})");
            var half = C.EngineAngles(0.5);
            check(Near(half.Hour, 0f) && Near(half.Minute, 0f), "CH2b", "timeOfDay 0.5 (12:00) = both hands at 12 (two laps a day)");
            check(C.HourTurnsPerDay == 2f && C.MinuteTurnsPerDay == 24f && C.TimeRotationType == 26, "CH2c",
                  "hour hand 2 turns a day, minute hand 24, BoneType.TimeRotation = 26");

            // CH3: names
            check(C.IsHandBone("ClockHour0") && C.IsHandBone("ClockMinute3") && C.IsHandBone("ClockHour12"), "CH3",
                  "ClockHour<k> and ClockMinute<k> are hand bones");
            check(!C.IsHandBone("ClockHour") && !C.IsHandBone("ClockMinute") && !C.IsHandBone("ClockHourA") && !C.IsHandBone("clockHour0") &&
                  !C.IsHandBone("Root") && !C.IsHandBone("Bullwheel0") && !C.IsHandBone(null) && !C.IsHandBone(""), "CH3b",
                  "no index, a letter index, lower case, Root, a bullwheel, null and empty are no hand bones");
            check(C.ExpectedSpeed("ClockHour1") == 2f && C.ExpectedSpeed("ClockMinute1") == 24f && C.ExpectedSpeed("Root") == 0f, "CH3c",
                  "speed by name: hour 2, minute 24, other 0");

            // CH4: the bone check
            check(C.CheckBone("ClockHour0", 26, 2f) == null && C.CheckBone("ClockMinute0", 26, 24f) == null, "CH4",
                  "type 26 with speed 2 / 24 is right");
            string ccw = C.CheckBone("ClockMinute2", 26, -24f);
            check(ccw != null && ccw.Contains("counterclockwise"), "CH4b", $"a negated speed reads counterclockwise ({ccw})");
            string type = C.CheckBone("ClockHour2", 0, 2f);
            check(type != null && type.Contains("m_Type 0"), "CH4c", $"a bone left at type 0 is named ({type})");
            string swap = C.CheckBone("ClockHour2", 26, 24f);
            check(swap != null && swap.Contains("want 2"), "CH4d", $"an hour bone with the minute speed is named ({swap})");
            check(C.CheckBone("Bullwheel0", 0, 0f) == null, "CH4e", "a bone that is no hand is not judged");

            // CH5: the line
            var none = new List<C.ClockState>
            {
                new C.ClockState { Prefab = C.LodgePrefab, Found = true },
                new C.ClockState { Prefab = C.TramBasePrefab, Found = false },
            };
            string line = C.CostLine(none, 0.04);
            check(!C.AnyProblem(none) && line.StartsWith("Clocks [cost]: 0 ms per frame from the mod (0 of 2", StringComparison.Ordinal) &&
                  line.Contains("SkiLodgeGrand painted hands") && line.Contains("SkiTramBaseStationBuilding not loaded") && line.Contains("check 0.04 ms"),
                  "CH5", $"painted and missing clocks are no problem and are named ({line})");
            var ok = new List<C.ClockState>
            {
                new C.ClockState { Prefab = C.LodgePrefab, Found = true, Hands = 8 },
                new C.ClockState { Prefab = C.TramBasePrefab, Found = true, Hands = 8 },
            };
            line = C.CostLine(ok, 0.1);
            check(!C.AnyProblem(ok) && line.Contains("(2 of 2") && line.Contains("SkiLodgeGrand 8 hand bones OK"), "CH5b",
                  $"two rigged clocks turn ({line})");
            var wrong = new List<C.ClockState>
            {
                new C.ClockState { Prefab = C.LodgePrefab, Found = true, Hands = 8, Bad = 1, FirstProblem = "ClockHour0: m_Type 0" },
                new C.ClockState { Prefab = C.TramBasePrefab, Found = true, Hands = 6 },
            };
            line = C.CostLine(wrong, 0.1);
            check(C.AnyProblem(wrong) && line.Contains("(0 of 2") && line.Contains("1 WRONG (ClockHour0: m_Type 0)") &&
                  line.Contains("6 hand bones, want a multiple of 8"), "CH5c", $"a wrong bone and a dial without hands are problems ({line})");
            check(C.IsClockPrefab("SkiLodgeGrand") && C.IsClockPrefab("SkiTramBaseStationBuilding") && !C.IsClockPrefab("SkiBaseStationBuilding"),
                  "CH5d", "the two clock prefabs, no station");

            // CH6: the twins
            string py = Read("assets/blender/clock_hands.py");
            check(py != null && Regex.IsMatch(py, @"^HOUR_REV_PER_DAY = 2\.0\b", RegexOptions.Multiline) &&
                  Regex.IsMatch(py, @"^MINUTE_REV_PER_DAY = 24\.0\b", RegexOptions.Multiline) &&
                  Regex.IsMatch(py, @"^BONE_TYPE_TIME_ROTATION = 26\b", RegexOptions.Multiline) &&
                  Regex.IsMatch(py, @"^HOUR_BONE, MINUTE_BONE = ""ClockHour"", ""ClockMinute""", RegexOptions.Multiline), "CH6",
                  "clock_hands.py writes the same speeds, type and bone names");
            string retro = Read("mod/SkiResortMod/Systems/BoneRetrofitSystem.cs");
            check(retro != null && retro.Contains("(nameof(BuildingPrefab), \"SkiLodgeGrand\")") &&
                  retro.Contains("(nameof(BuildingPrefab), \"SkiTramBaseStationBuilding\")") && retro.Contains("ClockHandRules.IsHandBone(name)"),
                  "CH6b", "the retrofit lists both clocks and treats hand bones as driven (an old save gets the skeleton)");

            // CH7: the mirror
            foreach (string name in new[] { C.LodgePrefab, C.TramBasePrefab })
            {
                string prefab = Read($"gamedata-mirror/ImportedData/{name}/{name}.Prefab");
                Match em = prefab == null ? Match.Empty : Regex.Match(prefab, @"""m_ElectricityConsumption"":\s*(\d+)");
                check(prefab != null && prefab.Contains("\"0|Game.Prefabs.BuildingPrefab, Game\"") && em.Success && int.Parse(em.Groups[1].Value) > 0,
                      "CH7", $"{name} is a BuildingPrefab with an electricity consumption (vanilla stops its hands without power)");
            }

            // CH8: clockwise from the front. The viewer stands on the bone's +Y (it points out of the dial) and looks down -Y, with +Z as
            // the viewer's up (the bone frame of a hand at 12). A hand at 12 (+Z) turned by +90 degrees must point to 3, the viewer's right.
            float3 hand = math.mul(quaternion.RotateY(math.radians(90f)), new float3(0f, 0f, 1f));
            check(math.abs(hand.x - 1f) < 1e-5f && math.abs(hand.z) < 1e-5f, "CH8",
                  $"RotateY(+90) turns +Z to +X (got {hand}): BullwheelMath's convention");
            // Unity's screen basis: right = cross(up, forward) (Vector3.Cross(up, forward) = right). Up +Z, forward -Y: right = +X, so
            // 12 -> 3 is clockwise.
            float3 right = math.cross(new float3(0f, 0f, 1f), new float3(0f, -1f, 0f));
            check(math.abs(right.x - 1f) < 1e-5f, "CH8b", $"the viewer's right is +X (got {right}): +m_Speed runs clockwise seen from the front");
        }

        private static string Read(string rel)
        {
            string p = rel.Replace('/', Path.DirectorySeparatorChar);
            return File.Exists(p) ? File.ReadAllText(p) : null;
        }
    }
}
