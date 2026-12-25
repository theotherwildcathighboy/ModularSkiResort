// B-9: the numbers on chairs. The pick of the nearest carriers (ChairNumberSystem.PickJob's math) with 3,000 carriers all in the picture and in
// range, far more than a city shows at once, and the mesh of a plate set, built when a plate moves on to another carrier.
// One thread on the .NET 8 JIT. The game runs the pick as a Burst job, so this is an upper bound without the component lookups.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace MoverBench
{
    internal static class ChairNumberBench
    {
        private const int Carriers = 3000, Passes = 600;
        private const float PickBudgetMs = 0.15f, MeshBudgetMs = 0.03f;

        private struct Picks : ChairNumberRules.IPicks
        {
            public (int Index, float D2)[] List;
            public float D2(int slot) => List[slot].D2;
            public void Set(int slot, int index, float d2) => List[slot] = (index, d2);
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            var rnd = new Unity.Mathematics.Random(0xB9u);
            var at = new float3[Carriers];
            for (int i = 0; i < Carriers; i++)
                at[i] = new float3(rnd.NextFloat(-8f, 8f), rnd.NextFloat(-6f, 6f), rnd.NextFloat(20f, 70f));
            var picks = new Picks { List = new (int, float)[ChairNumberRules.PoolSize] };
            float cone = ChairNumberRules.ViewCone(45f, 16f / 9f);
            var samples = new List<double>();
            int count = 0;
            for (int p = 0; p < Passes * 2; p++)
            {
                long t0 = Stopwatch.GetTimestamp();
                count = 0;
                for (int i = 0; i < Carriers; i++)
                    if (ChairNumberRules.Shows(at[i], new float3(0f, 0f, 1f), cone, 74f, out float d2))
                        ChairNumberRules.Offer(ref picks, ref count, ChairNumberRules.PoolSize, i, d2);
                if (p >= Passes)
                    samples.Add(Ms(t0));
            }
            Report("the pick", $"{Carriers} carriers in the picture", samples, PickBudgetMs, check);
            check(count == ChairNumberRules.PoolSize, "bench/B-9", $"{count} plates");

            var pos = new List<float3>();
            var normal = new List<float3>();
            var uv = new List<float2>();
            var tris = new List<int>();
            samples.Clear();
            for (int p = 0; p < Passes * 2; p++)
            {
                long t0 = Stopwatch.GetTimestamp();
                ChairNumberRules.Build(ChairNumberRules.PlatesOf("gondola"), p % 999 + 1, pos, normal, uv, tris);
                if (p >= Passes)
                    samples.Add(Ms(t0));
            }
            Report("one new plate set", "a cabin, three plates", samples, MeshBudgetMs, check);
            long s0 = Stopwatch.GetTimestamp();
            int bytes = ChairNumberRules.Pixels().Length;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "BENCH B-9 the digits' picture, once per game start: {0:F1} ms, {1} KB", Ms(s0), bytes / 1024));
        }

        private static double Ms(long t0) => (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

        private static void Report(string what, string of, List<double> samples, float budgetMs, Func<bool, string, string, bool> check)
        {
            samples.Sort();
            double p50 = samples[samples.Count / 2], p95 = samples[samples.Count * 95 / 100];
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "BENCH B-9 chair numbers, {0} ({1}; one thread, JIT): p50 {2:F4} / p95 {3:F4} ms", what, of, p50, p95));
            check(p50 <= budgetMs, "bench/B-9", $"{what}: p50 {p50:F4} ms (budget {budgetMs} ms)");
        }
    }
}
