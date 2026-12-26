// SlideTreeTests - the trees in a slide's snow (SlideTreeRules.cs).
//   AV-T1  the share each size takes, stumps in the middle and dead trees at the side, the state after it, what holds the snow of a start zone
//   AV-T2  the numbers are the game's own tree states, and no tree is deleted (source gates)
//   AV-T3  no runaway: over many years a forest in a start zone that slides has fewer trees than one that does not, but it grows back, and the slides never pass those of a bare slope

using System;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;
using Random = System.Random;

namespace ResortBatch
{
    public static class SlideTreeTests
    {
        private const string SystemsDir = "mod/SkiResortMod/Systems", Climate = "tests/ResortBatch/fixtures/climate/PolarTwinMountainClimate.csv";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Shares(check);
            Gates(check);
            Years(check);
        }

        private static void Shares(Func<bool, string, string, bool> check)
        {
            foreach ((byte size, float share) in new[] { ((byte)1, 0f), ((byte)2, 0f), ((byte)3, 0.4f), ((byte)4, 0.8f), ((byte)5, 0.95f) })
            {
                int hit = 0, dead = 0, edgeDead = 0, edgeHit = 0;
                const int n = 40000;
                for (int i = 0; i < n; i++)
                {
                    float edge = (i % 200) / 199f;
                    TreeFate f = SlideTreeRules.Of(size, new float2(i % 200 * 3.7f, i / 200 * 4.1f), edge, 77u);
                    hit += f != TreeFate.Stands ? 1 : 0;
                    dead += f == TreeFate.Dead ? 1 : 0;
                    edgeHit += f != TreeFate.Stands && edge > 0.8f ? 1 : 0;
                    edgeDead += f == TreeFate.Dead && edge > 0.8f ? 1 : 0;
                }
                check(math.abs(hit / (float)n - share) < 0.01f, "AV-T1", $"a slide of size {size} takes {hit * 100f / n:F1} % of the trees, not {share * 100f:F0} %");
                if (hit > 0)
                    check(math.abs(dead / (float)hit - 0.325f) < 0.02f && edgeDead > 0.45f * edgeHit, "AV-T1", $"size {size}: {dead * 100f / hit:F0} % of the hit trees stay upright, {edgeDead * 100f / edgeHit:F0} % at the side");
            }
            int same = 0;
            for (int i = 0; i < 1000; i++)
                same += SlideTreeRules.Of(3, new float2(i * 5f, 0f), 0f, 1u) == SlideTreeRules.Of(3, new float2(i * 5f, 0f), 0f, 2u) ? 1 : 0;
            check(same < 700, "AV-T1", "two slides take the same trees");
            check(!SlideTreeRules.Holds(0) && SlideTreeRules.Holds(SlideTreeRules.Teen) && SlideTreeRules.Holds(SlideTreeRules.Adult) && SlideTreeRules.Holds(SlideTreeRules.Elderly) &&
                  !SlideTreeRules.Holds(SlideTreeRules.DeadTree) && !SlideTreeRules.Holds(SlideTreeRules.StumpTree), "AV-T1", "a child, a dead tree or a stump holds the snow, or a grown tree does not");
            const byte adult = SlideTreeRules.Adult | SlideTreeRules.Collected | 64;
            check(SlideTreeRules.After(adult, TreeFate.Dead) == (SlideTreeRules.DeadTree | 64) && SlideTreeRules.After(adult, TreeFate.Stump) == (SlideTreeRules.StumpTree | 64) &&
                  SlideTreeRules.After(adult, TreeFate.Stands) == adult, "AV-T1", "the state after a slide is wrong");
        }

        private static void Gates(Func<bool, string, string, bool> check)
        {
            string s = File.ReadAllText(Path.Combine(SystemsDir, "SlideTreeSystem.cs")), forest = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Forest.cs")),
                look = File.ReadAllText(Path.Combine(SystemsDir, "SkiHazardSystem.Look.cs"));
            check(!s.Contains("AddComponent<Deleted>") && !s.Contains("DestroyEntity"), "AV-T2", "a slide deletes trees: they would never come back");
            check(s.Contains("HasComponent<Owner>(e)") && s.Contains("Kept.IsComponentEnabled(e)") && s.Contains("Snow.Hits(p)"), "AV-T2", "a slide takes a tree with an owner, one that never grows back, or one outside its snow");
            check(forest.Contains("if (SkiResortSettings.AvalanchesOn && NaturalDisastersOn)\n                SlideTreeSystem") || forest.Contains("if (SkiResortSettings.AvalanchesOn && NaturalDisastersOn)\r\n                SlideTreeSystem"), "AV-T2",
                  "trees break with the avalanches or the natural disasters off");
            check(!look.Contains("BreakTrees"), "AV-T2", "the small controlled release breaks trees");
        }

        /// <summary>One tree with the game's own growth (TreeGrowthSystem: 32 ticks a day, a day is a month).</summary>
        private struct Tree
        {
            public byte State;
            public int Growth;

            public void Tick(Random rng)
            {
                int most = SlideTreeRules.Holds(State) ? (State & SlideTreeRules.Teen) != 0 ? 938 : 548 : State == 0 ? 1280 : 2304;
                Growth += rng.Next(most) >> 8;
                if (Growth < 256)
                    return;
                Growth = 0;
                State = State == 0 ? SlideTreeRules.Teen : State == SlideTreeRules.Teen ? SlideTreeRules.Adult : State == SlideTreeRules.Adult ? SlideTreeRules.Elderly : State == SlideTreeRules.Elderly ? SlideTreeRules.DeadTree : (byte)0;
            }
        }

        /// <summary>Years on the steepest slope of the snowiest climate that nobody controls. Returns the slides of size 3 and up a year.</summary>
        private static double Slope(float[] air, float[] rain, double[] danger, int count, bool falls, bool always, out double anchor, out double early, out double late)
        {
            const int years = 400, zone = 40;   // hours of the year's table: 24 a day, 12 days
            const float y = 2000f;
            var rng = new Random(11);
            var trees = new Tree[count];
            for (int i = 0; i < count; i++)
                trees[i].State = SlideTreeRules.Adult;
            int n = air.Length, large = 0;
            double sum = 0.0, a = 1.0;
            early = late = 0.0;
            float load = 0f;
            for (int t = 0; t < n * years; t++)
            {
                int hour = t % n;
                load = SlopeLoadRules.Until(load, (hour + n - 1) % n, hour, rain, air, y, 0f, 0.01f, 0f);
                if (t % 3 != 2)   // 32 ticks in 24 hours: 4 in 3
                    for (int i = 0; i < count; i++)
                        trees[i].Tick(rng);
                else
                    for (int i = 0; i < count; i++)
                    {
                        trees[i].Tick(rng);
                        trees[i].Tick(rng);
                    }
                if (hour % 24 != 5)
                    continue;
                int holds = 0;
                foreach (Tree w in trees)
                    holds += SlideTreeRules.Holds(w.State) ? 1 : 0;
                a = HazardWorldRules.AnchorFactor(HazardWorldRules.TreesPerHa(holds, HazardWorldRules.StartZoneAreaM2(zone, zone)));
                sum += a;
                double h = Math.Min(1.0, danger[hour] * a), chance = Math.Min(1.0, HazardSlideRules.Chance(h) * SlopeLoadRules.ChanceFactor(load));
                bool slides = always ? hour / 24 == 6 : rng.NextDouble() < chance;
                if (!slides)
                    continue;
                byte size = always ? (byte)5 : AvalancheSizeRules.Roll(h, SlopeLoadRules.SizeLoad(load), rng.NextDouble());
                load = SlopeLoadRules.Left(load, size);
                if (size < SlideTreeRules.FromSize)
                    continue;
                large++;
                if (t < n * years / 2)
                    early++;
                else
                    late++;
                if (falls)
                    for (int i = 0; i < count; i++)
                        if (SlideTreeRules.Holds(trees[i].State) && rng.NextDouble() < SlideTreeRules.Share(size))
                        {
                            trees[i].State = SlideTreeRules.After(trees[i].State, TreeFate.Stump);
                            trees[i].Growth = 0;
                        }
            }
            anchor = sum / (n * years / 24);
            return large / (double)years;
        }

        private static void Years(Func<bool, string, string, bool> check)
        {
            HazardTests.ReadClimate(Climate, out float[] air, out float[] rain);
            const float y = 2000f;
            double scale = AvalancheRules.StormScaleAt(rain, air, y, 0f, 0.01f, 0f, out _, out _);
            var danger = new double[air.Length];
            for (int i = 0; i < danger.Length; i++)
            {
                AvalancheRules.Weather(rain, air, i, AvalancheRules.RingHours, y, 0f, 0.01f, 0f, out double cm, out int warm);
                danger[i] = AvalancheRules.DangerOf(1f, cm, warm, scale, 100);
            }
            float area = HazardWorldRules.StartZoneAreaM2(40f, 40f);
            double bare = Slope(air, rain, danger, 0, true, false, out _, out _, out _);
            foreach (int perHa in new[] { 60, 90, 130, 250 })
            {
                int count = (int)Math.Round(perHa * area / 10000f);
                double stands = Slope(air, rain, danger, count, false, false, out double held, out _, out _), falls = Slope(air, rain, danger, count, true, false, out double open, out double early, out double late);
                Slope(air, rain, danger, count, true, true, out double yearly, out _, out _);
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "INFO  trees/AV-T3 {0} trees per ha: slides of size 3 and up a year {1:F3} with trees that never fall, {2:F3} with trees that do, {3:F3} on a bare slope | anchor {4:F2}, {5:F2}; after a size 5 slide every year {6:F2}",
                    perHa, stands, falls, bare, held, open, yearly));
                check(falls <= bare * 1.35 + 0.02 && late <= early * 1.5 + 8.0, "AV-T3", $"{perHa} trees per ha: the slides run away: {falls:F3} a year against {bare:F3} on a bare slope, {early} in the first half and {late} in the second");
                check(perHa < 130 || yearly < 0.97, "AV-T3", $"{perHa} trees per ha: a slope that slides every year never gets its forest back: anchor {yearly:F2}");
            }
        }
    }
}
