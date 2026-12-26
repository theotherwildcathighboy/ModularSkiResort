// MountainGround.cs - what lies on the ground of the hub's painted mountain: the height of the snow line in steps, and the leaves of the season.
// The hub samples the game's snow map on a grid over the ski area and asks StepOf for the line that divides snow from bare ground best. A step
// is an eighth of the area's height, and a new step must fit clearly better than the last one, so a year has a handful of pictures.
// Pure rules, tested by tests/PanoramaBatch (MountainGate). Nothing is saved.

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Step 0 = all under snow, Steps = none anywhere, between them LineM (m) is the height the snow starts at.</summary>
    internal struct MountainGround
    {
        public int Step, Leaf;
        public float LineM;
    }

    internal static class MountainGroundRules
    {
        public const int Steps = 8;
        /// <summary>Samples along one side of the grid over the area.</summary>
        public const int Grid = 14;
        /// <summary>From this depth (m, as fallen) the ground reads as white.</summary>
        public const float SnowyM = 0.04f;
        /// <summary>A new step must explain this share of the samples more than the last one.</summary>
        public const float KeepShare = 0.05f;
        /// <summary>A trail holds snow from OnCm on until it has less than OffCm.</summary>
        public const int OnCm = 8, OffCm = 4;
        /// <summary>PanoramaState.Fall: green, fall colors, bare twigs.</summary>
        public const int LeafGreen = 0, LeafFall = 1, LeafNone = 2;
        /// <summary>The fall before the winter and the leafless weeks after it (shares of the year).</summary>
        private const float FallYear = 0.19f, LateYear = 0.06f;

        /// <summary>The step that fits the samples best (x = height in m, y = 1 with snow). <paramref name="had"/>: the last step, -1 = none.
        /// An area of little height has no line: all snow or none, by the greater part.</summary>
        public static int StepOf(List<float2> samples, int had, out float lo, out float hi)
        {
            lo = float.MaxValue;
            hi = float.MinValue;
            foreach (float2 s in samples)
            {
                lo = math.min(lo, s.x);
                hi = math.max(hi, s.x);
            }
            if (samples.Count == 0)
            {
                lo = hi = 0f;
                return had;
            }
            bool flat = hi - lo <= PanoramaPasses.FlatReliefM;
            int best = 0, bestOff = int.MaxValue, hadOff = int.MaxValue;
            for (int step = 0; step <= Steps; step += flat ? Steps : 1)
            {
                float line = LineM(step, lo, hi);
                int off = 0;
                foreach (float2 s in samples)
                    off += (step > 0 && (step == Steps || s.x < line)) == s.y > 0.5f ? 1 : 0;
                if (off < bestOff)
                {
                    bestOff = off;
                    best = step;
                }
                if (step == had)
                    hadOff = off;
            }
            return hadOff != int.MaxValue && hadOff - bestOff <= KeepShare * samples.Count ? had : best;
        }

        public static float LineM(int step, float lo, float hi) => lo + (hi - lo) * step / Steps;

        /// <summary>The leaves on a date (shares of the year, as SkiClimateCalendar.WinterWindow).</summary>
        public static int LeafOf(float date, float winterStart, float winterEnd)
        {
            float winter = math.frac(winterEnd - winterStart);
            if (math.frac(date - winterStart) < winter + LateYear)
                return LeafNone;
            return math.frac(winterStart - date) < FallYear ? LeafFall : LeafGreen;
        }

        /// <summary>Whether a trail holds snow: its mean depth (cm, -1 = not measured: as before).</summary>
        public static bool TrailSnowy(int depthCm, bool had) => depthCm < 0 ? had : depthCm >= OnCm || had && depthCm >= OffCm;
    }
}
