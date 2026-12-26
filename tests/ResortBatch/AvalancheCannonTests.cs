// AvalancheCannonTests - the avalanche cannon (AvalancheCannonRules.cs).
//   AV-K1  the reach: 150 m in plan to any point of the start zone, never from below it; the nearest cannon takes the trail
//   AV-K2  the prices: the gas is a tenth of the patrol's charge, the cannon pays after 10 to 20 storm mornings
//   AV-K3  what is left of a slide's chance
//   AV-K4  source gates: the mornings and the hour are the player's blast's, never a closed resort or trail, no second shot, one place that pays,
//          and a trail of a cannon is not in the morning row
//   AV-K5  the ground under it: the slope and its fall line, the pipe down the slope, too gentle, too steep

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class AvalancheCannonTests
    {
        private const string SystemsDir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            float2 a = new float2(0f, 0f), b = new float2(0f, 100f);
            check(math.abs(AvalancheCannonRules.DistanceM(new float2(30f, 50f), a, b) - 30f) < 1e-3f && math.abs(AvalancheCannonRules.DistanceM(new float2(0f, 140f), a, b) - 40f) < 1e-3f &&
                  math.abs(AvalancheCannonRules.DistanceM(new float2(3f, 4f), a, a) - 5f) < 1e-3f, "AV-K1", "the distance to a start zone is wrong (beside it, past its end, a point)");
            foreach ((float x, float y, float z, bool reaches, string what) in new[]
            {
                (0f, 520f, -150f, true, "exactly 150 m above the zone"),
                (0f, 520f, -151f, false, "151 m above the zone"),
                (150f, 460f, 50f, true, "beside its middle"),
                (0f, 450f, 100f, true, "at the height of its lower end"),
                (0f, 449f, 120f, false, "below it"),
                (0f, 520f, 250f, true, "a ridge across, 150 m past its lower end"),
            })
                check(AvalancheCannonRules.Reaches(new float3(x, y, z), a, b, 450f) == reaches, "AV-K1", "a cannon " + what + (reaches ? " does not reach it" : " reaches it"));
            var two = new List<float3> { new float3(0f, 520f, -120f), new float3(60f, 500f, 50f), new float3(5f, 400f, 50f) };
            check(AvalancheCannonRules.Nearest(two, a, b, 450f) == 1 && AvalancheCannonRules.Nearest(new List<float3>(), a, b, 450f) == -1 &&
                  AvalancheCannonRules.Nearest(two, a + new float2(5000f, 0f), b + new float2(5000f, 0f), 450f) == -1, "AV-K1", "the nearest cannon that reaches the zone is not taken");

            int saved = AvalancheMorningRules.BlastCostPerTrail - AvalancheCannonRules.GasPerTrail;
            double one = (double)AvalancheCannonRules.BuildCost / saved, pair = one / 2.0;
            check(AvalancheCannonRules.GasPerTrail * 10 == AvalancheMorningRules.BlastCostPerTrail && one <= 20.0 && pair >= 9.0, "AV-K2",
                  "the cannon pays after " + one.ToString("F1") + " storm mornings with one trail and " + pair.ToString("F1") + " with two, want 10 to 20");
            check(SkiCatalog.Cannon.BuildCost == AvalancheCannonRules.BuildCost && SkiCatalog.Cannon.Upkeep == 0, "AV-K2", "the catalog's cannon has another price or a monthly bill");

            check(AvalancheCannonRules.SlideShareOf(true, true) == 0.0 && AvalancheCannonRules.SlideShareOf(true, false) == 0.0 && AvalancheCannonRules.SlideShareOf(false, false) == 1.0 &&
                  AvalancheCannonRules.SlideShareOf(false, true) > 0.0 && AvalancheCannonRules.SlideShareOf(false, true) < 0.5, "AV-K3", "a cannon's trail slides never, or as often as one without it");

            foreach (float deg in new[] { 1f, 10f, 14.9f, 15.1f, 30f, 41.9f, 42.1f, 60f })
                foreach (float yaw in new[] { 0f, 77f, 200f })
                {
                    float2 fall = new float2(math.sin(math.radians(yaw)), math.cos(math.radians(yaw)));
                    float got = AvalancheCannonRules.SlopeDeg(p => 900f - math.tan(math.radians(deg)) * math.dot(p, fall), new float2(400f, -300f), out float2 down);
                    check(math.abs(got - deg) < 0.05f && math.dot(down, fall) > 0.999f, "AV-K5", "a slope of " + deg + " degrees to " + yaw + " reads " + got + " degrees to " + down);
                    CannonSpot want = deg < 15f ? CannonSpot.Flat : deg > 42f ? CannonSpot.Steep : CannonSpot.Good;
                    check(AvalancheCannonRules.Judge(got, down, down) == want, "AV-K5", "a cannon down a slope of " + deg + " degrees stands " + AvalancheCannonRules.Judge(got, down, down));
                    check(want != CannonSpot.Good || AvalancheCannonRules.Judge(got, down, -down) == CannonSpot.Turned && AvalancheCannonRules.Judge(got, down, new float2(down.y, -down.x)) == CannonSpot.Turned,
                          "AV-K5", "a cannon turned uphill or across the slope is not named");
                }
            check(AvalancheCannonRules.SlopeDeg(p => 500f, float2.zero, out float2 none) < AvalancheCannonRules.LevelDeg && math.all(none == 0f), "AV-K5", "level ground has a fall line");

            string cannon = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Cannon.cs")), morning = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Morning.cs"));
            int step = cannon.IndexOf("private bool CannonStep(", StringComparison.Ordinal), pay = cannon.IndexOf("m_Cannons.Shot(", StringComparison.Ordinal), open = cannon.IndexOf("OpenAt(trail", StringComparison.Ordinal);
            check(step > 0 && open > step && pay > open && cannon.IndexOf("m_Cannons.Shot(", pay + 10, StringComparison.Ordinal) < 0, "AV-K4", "the gas is not paid once, after the trail's opening time");
            string body = step > 0 && open > step ? cannon.Substring(step, open - step) : "";
            foreach (string must in new[] { "SkiResortSettings.AvalanchesOn", "AvalancheMorningRules.InWindow(hour)", "m_MorningOpen.Contains(m.Gate)", "PlayerClosedTrail(trail)", "ReadMorning(trail,", "t.Gains || t.Quiet", "t.HeldFrom != 0" })
                check(body.Contains(must), "AV-K4", "a cannon fires without asking: " + must);
            check(cannon.Contains("AvalancheMorningRules.BlastUntil(") && cannon.Contains("m_BlastDue.Add("), "AV-K4", "the shot has its own hour or its own way down");
            check(morning.Contains(".Cannon"), "AV-K4", "the morning row does not ask for a trail's cannon");
            foreach (string no in new[] { "FlagDebris", "WithDebris", "DestroyBuilding", "HurtSkiers", "PayBlast" })
                check(!cannon.Contains(no), "AV-K4", "a shot does harm or takes the patrol's price: " + no);
        }
    }
}
