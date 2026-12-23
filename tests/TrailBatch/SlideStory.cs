// The slide's story in a slow city (AV-PC1): crown, bed, pile and cloud take the normal time at 14 simulation frames a second, in step.
// The pace itself and who may read it: tests/ResortBatch/HazardCloudTests.cs (AV-C15).

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>Real seconds from the release until the bed shows, the pile starts, the pile stands and the cloud ends, in a city that runs
        /// <paramref name="rate"/> game seconds a real second.</summary>
        private static float4 Story(float l, float pace, float rate)
        {
            var path = new[] { new float3(0f, 1000f, 0f), new float3(0f, 1000f - 0.5f * l, l) };
            float front = AvalancheCloudRules.StaggerS(l);
            int bed = -1, start = -1, stands = -1, ends = 0;
            for (int f = 0; stands < 0; f++)
            {
                AvalancheLookRules.Motion(AvalancheCloudRules.StoryS(f, pace), front, 30f, out float shown, out float pile, out bool moving);
                bed = bed < 0 && shown >= AvalancheLookRules.ShownAll ? f : bed;
                start = start < 0 && pile > 0f ? f : start;
                stands = moving ? -1 : f;
            }
            foreach (CloudPoint p in AvalancheCloudRules.Plan(path, 90f, pace))
                ends = Math.Max(ends, p.DelayFrames + p.LifeFrames);
            return new float4(bed, start, stands, ends) / (60f * rate);
        }

        private static void SlideStoryTests()
        {
            const float slow = 14f / 60f;
            float4 fast = Story(830f, 1f, 1f), before = Story(830f, 1f, slow), now = Story(830f, AvalancheCloudRules.Pace(slow, 1f), slow);
            Console.WriteLine($"INFO  AV-PC1 slide story, 830 m, real s (bed, pile starts, pile stands, cloud ends): normal {fast}, 14 frames a second {before} -> {now}");
            Check(math.cmax(math.abs(now - fast)) < 0.2f, "AV-PC1", "the slide's story in a slow city does not take the normal time");
            Check(before.z > 60f, "AV-PC1", "FAULT FIXTURE: without the pace the pile stands within a minute at 14 frames a second");
        }
    }
}
