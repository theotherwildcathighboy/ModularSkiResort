// ClockHandRules - the pure rules of the clock hands that follow the game clock. Linked into tests/BuildingBatch (ClockHandTests,
// CH1-CH7). The Blender twin is assets/blender/clock_hands.py (same numbers, same bone names).
//
// No code of ours turns a hand. The clocks (Grand Lodge tower, tram base station tower) carry one TimeRotation bone per hand
// (Game.Prefabs.BoneType.TimeRotation = 26, BoneType.cs:31, decompile 1.7.0f1). Vanilla poses it in ObjectInterpolateSystem's
// UpdateTransformDataJob (Burst, parallel, near-camera objects only, ObjectInterpolateSystem.cs:263-268), AnimateStaticBone :1022-1040:
// angle = timeOfDay x m_Speed, rotation = rest x RotateY(angle). timeOfDay is the rendered frame's day fraction, 0 = midnight
// (RenderingSystem.cs:231, TimeSystem.cs:104-107; the UI clock reads hour = 24 x the same fraction, TimeSystem.cs:187-194). m_Speed
// is authored in turns (MeshSystem.cs:479-480 converts it with the authored-rate rule), so in turns per game day: 2 for the hour hand, 24 for the
// minute hand. Unity is left-handed: a positive turn is clockwise seen from the tip of the bone's +Y, and our hand bones point out
// of the dial, so +m_Speed runs clockwise seen from the front (vanilla's TrainStation01ClockPointers01 points its bones into the
// dial and authors -2 / -24). The rest pose is 12:00. A hand stands still while its building has no power (RequireElectricity :1024).
// Cost: 0 ms per frame from the mod; the engine spends one switch case and a quaternion per hand bone of a near-camera clock.
//
// - HandAngles: the clock rule, degrees clockwise from 12 on a 12-hour face (30 per hour + 0.5 per minute; 6 per minute).
// - EngineAngles: what the engine draws for a day fraction with our speeds (timeOfDay x turns per day x 360).
// - IsHandBone / ExpectedSpeed: the bone names the generator writes (ClockHour<k>, ClockMinute<k>) and their m_Speed.
// - CheckBone: one bone of a clock mesh as the import surgery must leave it (type 26, the speed of its hand).

using System;

namespace SkiResortMod.Systems
{
    public static class ClockHandRules
    {
        /// <summary>Game.Prefabs.BoneType.TimeRotation (BoneType.cs:31, 1.7.0f1).</summary>
        public const int TimeRotationType = 26;
        /// <summary>The hour hand's m_Speed: turns per game day (two laps of a 12-hour face).</summary>
        public const float HourTurnsPerDay = 2f;
        /// <summary>The minute hand's m_Speed: turns per game day.</summary>
        public const float MinuteTurnsPerDay = 24f;
        public const string HourPrefix = "ClockHour";
        public const string MinutePrefix = "ClockMinute";

        /// <summary>(hour hand, minute hand) in degrees clockwise from 12, for a time of day.</summary>
        public static (float Hour, float Minute) HandAngles(int hour, int minute)
        {
            float h = 30f * Mod(hour, 12) + 0.5f * minute;
            return (Wrap(h), Wrap(6f * minute));
        }

        /// <summary>What the engine draws (ObjectInterpolateSystem.cs:1025) for a day fraction (0 = midnight), in degrees clockwise.</summary>
        public static (float Hour, float Minute) EngineAngles(double timeOfDay)
        {
            return (Wrap((float)(timeOfDay * HourTurnsPerDay * 360.0 % 360.0)), Wrap((float)(timeOfDay * MinuteTurnsPerDay * 360.0 % 360.0)));
        }

        /// <summary>A clock hand bone (ClockHour&lt;k&gt; or ClockMinute&lt;k&gt;).</summary>
        public static bool IsHandBone(string name) => IsHour(name) || IsMinute(name);

        /// <summary>The authored m_Speed of a hand bone (turns per game day), 0 for any other bone.</summary>
        public static float ExpectedSpeed(string name) => IsHour(name) ? HourTurnsPerDay : IsMinute(name) ? MinuteTurnsPerDay : 0f;

        /// <summary>One clock bone as the prefab carries it: null when right, else what is wrong (type, speed).</summary>
        public static string CheckBone(string name, int type, float speed)
        {
            if (!IsHandBone(name))
                return null;
            if (type != TimeRotationType)
                return $"{name}: m_Type {type}, want {TimeRotationType} (TimeRotation): the hand stands at 12";
            float want = ExpectedSpeed(name);
            if (Math.Abs(speed - want) > 1e-4f)
                return Math.Abs(speed + want) <= 1e-4f
                    ? $"{name}: m_Speed {speed}, want {want}: the hand runs counterclockwise"
                    : $"{name}: m_Speed {speed}, want {want} turns a day";
            return null;
        }

        /// <summary>The Grand Lodge (clock tower, four dials).</summary>
        public const string LodgePrefab = "SkiLodgeGrand";
        /// <summary>The tram base station (clock tower, four dials).</summary>
        public const string TramBasePrefab = "SkiTramBaseStationBuilding";
        /// <summary>Hand bones per clock building: four dials, two hands each.</summary>
        public const int HandsPerClock = 8;

        public static bool IsClockPrefab(string name) => name == LodgePrefab || name == TramBasePrefab;

        /// <summary>One clock prefab as the load found it.</summary>
        public struct ClockState
        {
            public string Prefab;
            public bool Found;
            /// <summary>Hand bones over all its meshes.</summary>
            public int Hands;
            /// <summary>Hand bones with a wrong type or speed.</summary>
            public int Bad;
            public string FirstProblem;
        }

        /// <summary>A clock that turns wrong or only in part: a hand bone authored wrong, or hands on some dials only. A clock without
        /// any hand bone is no problem (the painted 10:10 face, as shipped first).</summary>
        public static bool AnyProblem(System.Collections.Generic.IReadOnlyList<ClockState> clocks)
        {
            foreach (ClockState c in clocks)
                if (c.Bad > 0 || (c.Hands > 0 && c.Hands % HandsPerClock != 0))
                    return true;
            return false;
        }

        /// <summary>The once-per-load line (BoneRetrofitSystem): the per-frame cost, then each clock prefab's state.</summary>
        public static string CostLine(System.Collections.Generic.IReadOnlyList<ClockState> clocks, double checkMs)
        {
            var parts = new System.Collections.Generic.List<string>();
            int turning = 0;
            foreach (ClockState c in clocks)
            {
                string s;
                if (!c.Found)
                    s = $"{c.Prefab} not loaded";
                else if (c.Hands == 0)
                    s = $"{c.Prefab} painted hands (no hand bones)";
                else if (c.Bad > 0)
                    s = $"{c.Prefab} {c.Hands} hand bones, {c.Bad} WRONG ({c.FirstProblem})";
                else if (c.Hands % HandsPerClock != 0)
                    s = $"{c.Prefab} {c.Hands} hand bones, want a multiple of {HandsPerClock} (a dial without hands)";
                else
                {
                    s = $"{c.Prefab} {c.Hands} hand bones OK";
                    turning++;
                }
                parts.Add(s);
            }
            return $"Clocks [cost]: 0 ms per frame from the mod ({turning} of {clocks.Count} clock prefab(s) turn with the game clock through " +
                   $"vanilla TimeRotation bones, Burst, near camera only, powered buildings only); {string.Join("; ", parts)}; check {checkMs:F2} ms";
        }

        private static bool IsHour(string name) => Indexed(name, HourPrefix);
        private static bool IsMinute(string name) => Indexed(name, MinutePrefix);

        /// <summary>prefix + one or more digits.</summary>
        private static bool Indexed(string name, string prefix)
        {
            if (name == null || name.Length <= prefix.Length || !name.StartsWith(prefix, StringComparison.Ordinal))
                return false;
            for (int i = prefix.Length; i < name.Length; i++)
                if (name[i] < '0' || name[i] > '9')
                    return false;
            return true;
        }

        private static int Mod(int a, int m) => ((a % m) + m) % m;

        private static float Wrap(float deg)
        {
            float d = deg % 360f;
            return d < 0f ? d + 360f : d;
        }
    }
}
