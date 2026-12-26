// The avalanche cannon: a remote exploder that the player places above a start zone. It does the ski patrol's blast by itself at dawn.
//   Reach     every trail whose start zone lies within ReachM in plan, when the cannon does not stand below the zone.
//   Crew      one working patrol building in the trail's ski area runs all of them. The patrol's hectares do not matter.
//   Slides    a trail that only a cannon protects slides with SlideShare of the chance. A trail of the patrol never slides.
// Pure file (Unity.Mathematics), linked into tests/ResortBatch (AV-K1..AV-K4). Engine notes: EngineNotes/AvalancheCannonRules.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class AvalancheCannonRules
    {
        public const float ReachM = 150f;
        public const int BuildCost = 25000;
        public const int GasPerTrail = 150;   // one shot; the patrol takes AvalancheMorningRules.BlastCostPerTrail for the same trail
        public const double SlideShare = 0.25;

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
