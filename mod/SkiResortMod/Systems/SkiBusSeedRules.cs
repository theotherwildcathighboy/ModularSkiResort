// The number of people that the game shows for a Ski Bus. Our bus is DummyTraffic, and for such a vehicle the game draws the number from its
// PseudoRandomSeed (kDummyPassengers): PassengersSection for the vehicle panel, with pets, and BatchDataSystem for the lit windows (1.7.0f1).
// So a bus gets a seed whose draw is the number of people who are aboard, and no pets. Its color does not come from the seed (Game.Routes.Color).
// Pure file: Unity.Mathematics only (tests/ResortBatch "bus seed" replays the two readers). Engine notes: EngineNotes/SkiCoachSystem.md

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiBusSeedRules
    {
        private const uint DummyPassengers = 16686;   // Game.Common.PseudoRandomSeed.kDummyPassengers

        /// <summary>The seed for each number of people from 0 to <paramref name="capacity"/>: the first one of the 65,536. Once per load.</summary>
        public static ushort[] SeedsFor(int capacity)
        {
            var seeds = new ushort[Math.Max(0, capacity) + 1];
            var found = new bool[seeds.Length];
            for (int s = 0, left = seeds.Length; s <= ushort.MaxValue && left > 0; s++)
            {
                int people = Shown((ushort)s, seeds.Length - 1, out bool pets);
                if (pets || found[people])
                    continue;
                seeds[people] = (ushort)s;
                found[people] = true;
                left--;
            }
            return seeds;
        }

        /// <summary>What the vehicle panel shows for a bus whose own list of passengers is empty.</summary>
        private static int Shown(ushort seed, int capacity, out bool pets)
        {
            var random = new Unity.Mathematics.Random(math.max(1u, seed ^ DummyPassengers));   // PseudoRandomSeed.GetRandom
            random.NextUInt();
            random.NextUInt();
            int people = random.NextInt(0, capacity + 1);
            pets = people != 0 && random.NextInt(0, (people + random.NextInt(10)) / 10 + 1) > 0;
            return people;
        }
    }
}
