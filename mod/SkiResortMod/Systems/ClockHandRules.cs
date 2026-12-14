// ClockHandRules - the pure rules of the clock hands that follow the game clock. Linked into tests/BuildingBatch (ClockHandTests).
// The Blender twin is assets/blender/clock_hands.py (same numbers, same bone names): change both together.
// No code of ours turns a hand: vanilla poses each TimeRotation bone (type 26) as rest x RotateY(timeOfDay x m_Speed), with m_Speed in
// turns per game day (hour 2, minute 24). Our hand bones point out of the dial, so a positive speed runs clockwise from the front.
// The rest pose is 12:00. Cost: 0 ms per frame from the mod.
// Engine notes: EngineNotes/ClockHandRules.md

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
