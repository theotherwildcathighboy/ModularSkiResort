// AvalancheCannonTests - the avalanche cannon (AvalancheCannonRules.cs).
//   AV-K1  the reach in plan and in height, the nearest cannon, a zone behind the pipe, why a cannon clears nothing
//   AV-K2  the prices: the gas is a tenth of the patrol's charge, the cannon pays after 10 to 20 storm mornings   AV-K3  a morning slide's chance
//   AV-K4  source gates: never a closed resort or trail, no second shot, one place that pays, no row in the hub's morning
//   AV-K5  the ground under it: the slope and its fall line, the pipe down the slope, too gentle, too steep
//   AV-K6  a cannon never makes a trail more dangerous: at every danger and on any weather the chance to hurt a skier is at most the bare trail's
//   AV-K7  the puff at the mouth first, then the slide, its cloud and its bed together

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
                (150f, 505f, 50f, true, "beside its middle"),
                (0f, 498f, 0f, true, "with its mouth just above the upper end"),
                (0f, 497f, 0f, false, "with its mouth below the upper end"),
                (0f, 460f, 100f, false, "at the lower end"),
                (0f, 520f, 250f, true, "a ridge across, 150 m past its lower end"),
            })
                check(AvalancheCannonRules.Reaches(new float3(x, y, z), a, b, 500f) == reaches, "AV-K1", "a cannon " + what + (reaches ? " does not reach it" : " reaches it"));
            var two = new List<float3> { new float3(0f, 520f, -120f), new float3(60f, 500f, 50f), new float3(5f, 400f, 50f) };
            check(AvalancheCannonRules.Nearest(two, a, b, 500f) == 1 && AvalancheCannonRules.Nearest(new List<float3>(), a, b, 500f) == -1 &&
                  AvalancheCannonRules.Nearest(two, a + new float2(5000f, 0f), b + new float2(5000f, 0f), 500f) == -1, "AV-K1", "the nearest cannon that reaches the zone is not taken");
            float2 above = new float2(0f, -50f), front = new float2(0f, 1f);
            check(!AvalancheCannonRules.Behind(above, front, a, b) && AvalancheCannonRules.Behind(above, -front, a, b) && !AvalancheCannonRules.Behind(new float2(0f, 50f), front, a, b), "AV-K1",
                  "a zone in front of the pipe, behind it, or on both sides is not told apart");
            foreach ((int low, int reached, int patrolled, int own, CannonIdle want) in new[]
                     { (0, 0, 0, 0, CannonIdle.NoZone), (2, 0, 0, 0, CannonIdle.TooLow), (1, 1, 0, 0, CannonIdle.NoPatrol), (0, 2, 2, 0, CannonIdle.Taken), (0, 3, 2, 1, CannonIdle.None) })
                check(new CannonWork { Low = low, Reached = reached, Patrolled = patrolled, Own = own }.Idle == want, "AV-K1", "a cannon that should read " + want + " does not");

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

            Danger(check);
            for (float pace = 0.2f; pace <= 1f; pace += 0.2f)
                check(math.abs(AvalancheCloudRules.StoryS(AvalancheCloudRules.MouthLead(pace), pace) - 1f) < 0.05f, "AV-K7", "the slide does not come 1 s after the puff at the pace " + pace);
            string cloud = File.ReadAllText(Path.Combine(SystemsDir, "SkiAvalancheCloudSystem.cs")), look = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Look.cs"));
            check(cloud.Contains("if (Mouth.HasValue)") && cloud.Contains("start += (uint)AvalancheCloudRules.MouthLead(GraphPace);"), "AV-K7", "the cloud does not wait for the puff, or the puff waits for room");
            check(look.Contains("now + (uint)AvalancheCloudRules.MouthLead(pace)") && look.Contains("return frames >= 0;") && look.Contains("return Stage(ref look, ref pile, ref moving, c.Frame, now, c.Pace);") &&
                  !look.Contains("frames < 0"), "AV-K7", "the bed does not wait with the cloud, or a slide to come is drawn");

            string cannon = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Cannon.cs")), morning = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Morning.cs"));
            int step = cannon.IndexOf("private bool CannonStep(", StringComparison.Ordinal), pay = cannon.IndexOf("m_Cannons.Shot(", StringComparison.Ordinal), open = cannon.IndexOf("OpenAt(trail", StringComparison.Ordinal);
            int release = morning.IndexOf("ControlStep(due.Trail,", StringComparison.Ordinal), fired = morning.IndexOf("Fired(due.Cannon, m.Gate)", StringComparison.Ordinal);
            check(step > 0 && open > step && pay > cannon.IndexOf("private void Fired(", StringComparison.Ordinal) && cannon.IndexOf("m_Cannons.Shot(", pay + 10, StringComparison.Ordinal) < 0 &&
                  !morning.Contains("m_Cannons.Shot(") && release > 0 && fired > release, "AV-K4", "the gas is not paid once, when the shot goes off");
            string body = step > 0 && open > step ? cannon.Substring(step, open - step) : "";
            foreach (string must in new[] { "SkiResortSettings.AvalanchesOn", "AvalancheMorningRules.InWindow(hour)", "m_MorningOpen.Contains(m.Gate)", "PlayerClosedTrail(trail)", "ReadMorning(trail,", "t.Gains || t.Quiet", "t.HeldFrom != 0" })
                check(body.Contains(must), "AV-K4", "a cannon fires without asking: " + must);
            check(cannon.Contains("AvalancheMorningRules.BlastUntil(") && cannon.Contains("m_BlastDue.Add("), "AV-K4", "the shot has its own hour or its own way down");
            check(morning.Contains(".Cannon"), "AV-K4", "the morning row does not ask for a trail's cannon");
            foreach (string no in new[] { "FlagDebris", "WithDebris", "DestroyBuilding", "HurtSkiers", "PayBlast" })
                check(!cannon.Contains(no), "AV-K4", "a shot does harm or takes the patrol's price: " + no);
            string hazard = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.cs")), day = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Daytime.cs"));
            check(hazard.Contains("m.CannonOnly ? CannonDayRules.Step(") && hazard.Contains("dawn && CannonFiresFor(trail, m)") && day.Contains("CannonDayRules.SafeToday(") && !day.Contains("SlideShareOf"),
                  "AV-K6", "the city does not use the rule that this test proves");
        }

        /// <summary>The trail of a cannon and a bare one through the same three days, an hour at a time.</summary>
        private static void Danger(Func<bool, string, string, bool> check)
        {
            const int day = 40;
            var paths = new List<double[]>();
            for (int d = 0; d <= 100; d++)
            {
                var flat = new double[72];
                for (int k = 0; k < 72; k++)
                    flat[k] = d / 100.0;
                paths.Add(flat);
            }
            var random = new System.Random(394);
            for (int i = 0; i < 4000; i++)
            {
                var walk = new double[72];
                double at = random.NextDouble();
                for (int k = 0; k < 72; k++)
                    walk[k] = at = Math.Min(1.0, Math.Max(0.0, at + (random.NextDouble() - 0.5) * 0.3));
                paths.Add(walk);
            }
            int fired = 0, safer = 0, held = 0, old = 0;
            foreach (bool sometimes in new[] { false, true })
                foreach (double[] h in paths)
                {
                    HazardState bare = default, mine = default;
                    bare.DayKey = mine.DayKey = int.MinValue;
                    double hurtBare = 0.0, hurtMine = 0.0, prev = double.NaN;
                    for (int k = 0; k < 72; k++)
                    {
                        uint now = 5000000u + (uint)Math.Round(k * AvalancheRules.FramesPerHour);
                        int hour = k % 24, key = day + k / 24;
                        bool can = AvalancheMorningRules.QuietWindow(hour) && (!sometimes || random.Next(3) == 0);
                        bool was = CannonDayRules.ControlledOn(mine, key);
                        bare = AvalancheRules.Step(bare, h[k], prev, false, now, hour, key);
                        mine = CannonDayRules.Step(mine, h[k], can, now, hour, key);
                        prev = h[k];
                        if (!was && CannonDayRules.ControlledOn(mine, key))
                        {
                            fired++;
                            check(can && h[k] >= AvalancheRules.ReopenAt, "AV-K6", "a shot at danger " + h[k].ToString("F2") + ", or without a cannon that can fire");
                            mine.UntilFrame = AvalancheMorningRules.BlastUntil(mine.UntilFrame, hour, now);
                            HazardState lost = CannonDayRules.NoShot(mine);
                            check(!CannonDayRules.ControlledOn(lost, key) && ((lost.Flags & AvalancheRules.FlagRiskClosed) != 0) == ((bare.Flags & AvalancheRules.FlagRiskClosed) != 0), "AV-K6",
                                  "a shot that did not go off leaves the trail safe, or open where a bare one is closed");
                        }
                        double pBare = Hurt(bare, false, h[k], hour, key, now), pMine = Hurt(mine, true, h[k], hour, key, now);
                        check(pMine <= pBare, "AV-K6", "at danger " + h[k].ToString("F2") + ", hour " + hour + ", a cannon's trail hurts with the chance " + pMine + ", a bare one with " + pBare);
                        if (!CannonDayRules.ControlledOn(mine, key))
                            held += (AvalancheRules.ReasonOf(mine, now) == HazardReason.None) == (AvalancheRules.ReasonOf(bare, now) == HazardReason.None) ? 0 : 1;
                        else if (hour >= 9)
                            held += AvalancheRules.ReasonOf(mine, now) == HazardReason.None ? 0 : 1;
                        hurtBare += pBare;
                        hurtMine += pMine;
                    }
                    safer += hurtMine < hurtBare ? 1 : 0;
                }
            for (int d = 50; d <= 100; d++)   // the fault fixture: open all day at a quarter of the hourly chance
                old += AvalancheCannonRules.SlideShare * HazardWorldRules.DayChance(d / 100.0) > 0.0 ? 1 : 0;
            check(fired > 1000 && safer > 100 && old == 51, "AV-K6", "the test proves nothing: " + fired + " shots, " + safer + " safer paths, " + old + " dangers of the fault fixture");
            check(held == 0, "AV-K6", held + " hours in which a cannon's trail is closed and a bare one open, the other way round without a shot, or closed after the first chair with one");
        }

        private static double Hurt(in HazardState s, bool cannon, double h, int hour, int key, uint now) =>
            HazardWorldRules.DayGate(true, true, true, true, CannonDayRules.SafeToday(false, cannon, s, key), hour, AvalancheRules.ReasonOf(s, now) == HazardReason.None, false, h) == DaySlideGate.Roll
                ? HazardWorldRules.DayChance(h, HazardWorldRules.SkierWeightCap) : 0.0;
    }
}
