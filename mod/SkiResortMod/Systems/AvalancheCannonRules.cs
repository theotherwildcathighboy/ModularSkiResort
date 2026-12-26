// The avalanche cannon: a remote exploder that the player places above a start zone. It does the ski patrol's blast by itself at dawn.
//   Reach     every trail whose start zone lies within ReachM in plan, when the cannon does not stand below the zone.
//   Crew      one working patrol building in the trail's ski area runs all of them. The patrol's hectares do not matter.
//   Slides    a trail that only a cannon protects slides with SlideShare of the chance. A trail of the patrol never slides.
// Pure file (Unity.Mathematics), linked into tests/ResortBatch (AV-K1..AV-K4). Engine notes: EngineNotes/AvalancheCannonRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The ground under a cannon. Steep is refused, Flat and Turned get a warning.</summary>
    public enum CannonSpot : byte { None, Good, Flat, Steep, Turned }

    public static class AvalancheCannonRules
    {
        public const float ReachM = 150f;
        public const int BuildCost = 25000;
        public const int GasPerTrail = 150;   // one shot; the patrol takes AvalancheMorningRules.BlastCostPerTrail for the same trail
        public const double SlideShare = 0.25;
        public const float MinSlopeDeg = 15f, MaxSlopeDeg = 42f;   // the ground that the model is drawn for
        public const float LevelDeg = 2f;                         // below this the ground has no direction
        public const float MaxTurnDeg = 45f;                      // the pipe this far off the fall line at most
        private const float SlopeHalfM = 6f;
        public static readonly float3 MuzzleLocal = new float3(0f, 2.309f, 5.506f);   // the center of the pipe's mouth in the model

        /// <summary>The slope of the ground at <paramref name="p"/> in degrees, and its fall line (a unit vector in plan, zero on level ground).</summary>
        public static float SlopeDeg(Func<float2, float> height, float2 p, out float2 down)
        {
            var x = new float2(SlopeHalfM, 0f);
            float2 up = new float2(height(p + x) - height(p - x), height(p + x.yx) - height(p - x.yx)) / (2f * SlopeHalfM);
            down = -math.normalizesafe(up);
            return math.degrees(math.atan(math.length(up)));
        }

        /// <summary>How a cannon stands on this slope with its front to <paramref name="front"/>.</summary>
        public static CannonSpot Judge(float slopeDeg, float2 down, float2 front) =>
            slopeDeg > MaxSlopeDeg ? CannonSpot.Steep
            : slopeDeg < MinSlopeDeg ? CannonSpot.Flat
            : math.dot(math.normalizesafe(front), down) < math.cos(math.radians(MaxTurnDeg)) ? CannonSpot.Turned : CannonSpot.Good;

        /// <summary>The plan distance from <paramref name="p"/> to the start zone from <paramref name="a"/> to <paramref name="b"/>.</summary>
        public static float DistanceM(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len2 = math.dot(ab, ab);
            float t = len2 > 1e-6f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            return math.distance(p, a + t * ab);
        }

        /// <summary>A cannon at <paramref name="at"/> reaches the start zone whose lower end lies at <paramref name="bottomY"/>.</summary>
        public static bool Reaches(float3 at, float2 a, float2 b, float bottomY) => at.y >= bottomY && DistanceM(at.xz, a, b) <= ReachM;

        /// <summary>The nearest of <paramref name="cannons"/> that reaches the start zone, -1 without one.</summary>
        public static int Nearest(IReadOnlyList<float3> cannons, float2 a, float2 b, float bottomY)
        {
            int best = -1;
            for (int i = 0; i < cannons.Count; i++)
                if (Reaches(cannons[i], a, b, bottomY) && (best < 0 || DistanceM(cannons[i].xz, a, b) < DistanceM(cannons[best].xz, a, b)))
                    best = i;
            return best;
        }

        /// <summary>The share of a slide's chance that is left on a trail.</summary>
        public static double SlideShareOf(bool byPatrol, bool byCannon) => byPatrol ? 0.0 : byCannon ? SlideShare : 1.0;
    }
}
