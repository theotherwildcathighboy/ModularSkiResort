// Tests for the number of people that the game shows for a Ski Bus (SkiBusSeedRules).
//   bus seed   the two readers of the game (1.7.0f1), written again here, show the exact number for every number aboard, and no pets

using System;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SkiBusSeedTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            foreach (int capacity in new[] { 80, 120, 20, 1, 0 })
            {
                ushort[] seeds = SkiBusSeedRules.SeedsFor(capacity);
                int wrong = 0, pets = 0;
                for (int people = 0; people <= capacity; people++)
                {
                    Panel(seeds[people], capacity, out int shown, out int animals);
                    wrong += shown != people || Windows(seeds[people], capacity) != people ? 1 : 0;
                    pets += animals;
                }
                check(seeds.Length == capacity + 1 && wrong == 0 && pets == 0, "bus seed", $"{capacity} seats: the panel and the windows show every number from 0 to {capacity}, {wrong} wrong, {pets} pets");
            }
        }

        // PseudoRandomSeed.GetRandom(kDummyPassengers)
        private static Unity.Mathematics.Random Of(ushort seed)
        {
            var random = new Unity.Mathematics.Random(Math.Max(1u, seed ^ 16686u));
            random.NextUInt();
            random.NextUInt();
            return random;
        }

        // PassengersSection.OnProcess, with nobody in the vehicle's own buffer
        private static void Panel(ushort seed, int maxPassengers, out int passengers, out int pets)
        {
            Unity.Mathematics.Random random = Of(seed);
            passengers = Math.Max(0, random.NextInt(0, maxPassengers + 1));
            pets = 0;
            if (passengers == 0)
                return;
            int num = random.NextInt(0, (passengers + random.NextInt(10)) / 10 + 1);
            for (int l = 0; l < num; l++)
                pets += Math.Max(1, random.NextInt(0, 4));
        }

        // BatchDataSystem, ObjectProperty.BuildingState
        private static int Windows(ushort seed, int capacity) => Of(seed).NextInt(0, capacity + 1);
    }
}
