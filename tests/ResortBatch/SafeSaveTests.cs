// SS-1..SS-5: SafeSaveBook, guests on the hill written into the save as getting off. A small city holds guests on shared chairs, and a
// fault is planted at every step of a save in turn.
//   SS-1 what the save sees: every guest of ours getting off, without its tags; after the save the city is as before.
//   SS-2 a fault at any step, once: the city is as before when the save is over, the safe save is off and later saves change nothing.
//   SS-3 a way back that fails for a while: tried again until it is done; one guest that cannot be set back does not hold the others.
//   SS-4 a second save before the way back is done never notes the changed values as the guests' own.
//   SS-5 a guest or a vehicle that is gone meanwhile is no error.
// SS-SRC: the systems stand around the serializer and before the simulation, and the load step after the citizen link.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SafeSaveTests
    {
        private const uint GettingOff = 1u, InVehicle = 0x20u, Ready = 1u;

        private sealed class City : ISafeSaveCity
        {
            public readonly Dictionary<long, (uint Body, uint Seat, long Vehicle, long Citizen)> Guests = new Dictionary<long, (uint, uint, long, long)>();
            public readonly HashSet<long> Carts = new HashSet<long>(), Engaged = new HashSet<long>();
            public readonly List<string> Errors = new List<string>();
            public int Step, FailAt = -1, FailCount = 1;
            public long Broken;   // a guest whose flags can never be written

            public City(int n)
            {
                for (int i = 1; i <= n; i++)
                {
                    long chair = 1000 + i / 3;   // chairs with up to three guests
                    Guests[i] = (InVehicle | (i % 2 == 0 ? 0x100u : 0u), Ready | (i % 4 == 0 ? 2u : 0u), chair, 5000 + i);
                    Carts.Add(chair);
                    if (i % 5 != 0)
                        Engaged.Add(5000 + i);   // a guest without the tag must not get one
                }
            }

            private void Tick()
            {
                Step++;
                if (FailAt >= 0 && Step >= FailAt && Step < FailAt + FailCount)
                    throw new InvalidOperationException("step " + Step);
            }

            public string State() => string.Join(";", Guests.OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Value}")) + "|" +
                                     string.Join(",", Carts.OrderBy(x => x)) + "|" + string.Join(",", Engaged.OrderBy(x => x));

            public void Read(List<SafeSaveGuest> into)
            {
                Tick();
                foreach (var g in Guests)
                    into.Add(new SafeSaveGuest
                    {
                        Body = g.Key, Vehicle = g.Value.Vehicle, Citizen = g.Value.Citizen, BodyFlags = g.Value.Body, SeatFlags = g.Value.Seat,
                        SavedBodyFlags = g.Value.Body | GettingOff, SavedSeatFlags = g.Value.Seat, Cart = Carts.Contains(g.Value.Vehicle),
                        Engaged = Engaged.Contains(g.Value.Citizen),
                    });
            }

            public void SetFlags(long body, uint bodyFlags, uint seatFlags)
            {
                Tick();
                if (body == Broken && (bodyFlags & GettingOff) == 0)
                    throw new InvalidOperationException("broken guest");
                var g = Guests[body];
                Guests[body] = (bodyFlags, seatFlags, g.Vehicle, g.Citizen);
            }

            public void TakeTags(List<long> vehicles, List<long> citizens)
            {
                Tick();
                foreach (long v in vehicles)
                    Carts.Remove(v);
                Tick();
                foreach (long z in citizens)
                    Engaged.Remove(z);
            }

            public void GiveTags(List<long> vehicles, List<long> citizens)
            {
                Tick();
                foreach (long v in vehicles)
                    Carts.Add(v);
                Tick();
                foreach (long z in citizens)
                    Engaged.Add(z);
            }

            public bool IsAsBefore(in SafeSaveGuest g) =>
                !Guests.TryGetValue(g.Body, out var now) ||
                now.Body == g.BodyFlags && now.Seat == g.SeatFlags && (!g.Cart || Carts.Contains(g.Vehicle)) && (!g.Engaged || Engaged.Contains(g.Citizen));

            public void Error(string consequence, Exception e) => Errors.Add(consequence);
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            var city = new City(20);
            var book = new SafeSaveBook();
            string before = city.State();
            book.Mark(city);
            check(book.Pending && book.Guests == 20 && book.Vehicles == 7 && book.Citizens == 16, "SS-1", $"noted {book.Guests} guests, {book.Vehicles} vehicles, {book.Citizens} citizens");
            check(city.Guests.Values.All(g => (g.Body & GettingOff) != 0 && (g.Seat & Ready) != 0) && city.Carts.Count == 0 && city.Engaged.Count == 0, "SS-1",
                "a guest is saved in its seat or with a tag");
            book.PutBack(city);
            check(!book.Pending && !book.Off && city.State() == before && city.Errors.Count == 0, "SS-1", "the city differs after a save");
            int steps = city.Step;
            book.PutBack(city);
            check(city.Step == steps, "SS-1", "the way back runs without a save");
            var empty = new City(0);
            book.Mark(empty);
            check(!book.Pending, "SS-1", "a city without guests is left with something to put back");

            for (int at = 1; at <= steps; at++)
            {
                city = new City(20) { FailAt = at };
                book = new SafeSaveBook();
                before = city.State();
                book.Mark(city);
                book.PutBack(city);
                for (int i = 0; i < 3 && book.Pending; i++)
                    book.PutBack(city);
                check(city.State() == before && !book.Pending, "SS-2", $"the city differs after a fault at step {at}");
                check(book.Off && city.Errors.Count >= 1, "SS-2", $"a fault at step {at} left the safe save on or no line");
                int then = city.Step;
                book.Mark(city);
                check(city.Step == then && city.State() == before, "SS-2", "a save after a fault still changes the city");
            }

            city = new City(20) { FailAt = steps - 3, FailCount = 60 };
            book = new SafeSaveBook();
            before = city.State();
            book.Mark(city);
            for (int i = 0; i < SafeSaveBook.MaxTries && book.Pending; i++)
                book.PutBack(city);
            check(city.State() == before && !book.Pending, "SS-3", "a way back that failed for a while never got done");

            city = new City(20) { Broken = 7 };
            book = new SafeSaveBook();
            before = city.State();
            book.Mark(city);
            book.PutBack(city);
            check(city.Guests.Count(g => (g.Value.Body & GettingOff) != 0) == 1 && city.Carts.Count == 7 && city.Engaged.Count == 16, "SS-3",
                "one guest that cannot be set back holds others");
            for (int i = 0; i < 2 * SafeSaveBook.MaxTries; i++)
                book.PutBack(city);
            check(!book.Pending, "SS-3", "the way back is tried forever");

            city = new City(20);
            book = new SafeSaveBook();
            before = city.State();
            book.Mark(city);
            book.Mark(city);   // a second save, the way back of the first never ran
            book.PutBack(city);
            check(city.State() == before && !book.Off, "SS-4", "a second save took the changed values for the guests' own");

            city = new City(20);
            book = new SafeSaveBook();
            book.Mark(city);
            city.Guests.Remove(4);
            book.PutBack(city);
            check(!book.Off && city.Guests.Values.All(g => (g.Body & GettingOff) == 0), "SS-5", "a guest that is gone counts as a fault");

            string mod = File.ReadAllText(Path.Combine(Root(), "mod", "SkiResortMod", "Mod.cs"));
            foreach (string line in new[]
            {
                "UpdateBefore<SafeSaveSystem, Game.Serialization.BeginPrefabSerializationSystem>(SystemUpdatePhase.Serialize)",
                "UpdateAfter<SafeSaveUndoSystem, Game.Serialization.SerializerSystem>(SystemUpdatePhase.Serialize)",
                "UpdateAt<SafeSaveUndoSystem>(SystemUpdatePhase.PreSimulation)",
                "UpdateAfter<SafeSaveLoadSystem, Game.Serialization.ResidentSystem>(SystemUpdatePhase.Deserialize)",
            })
                check(mod.Contains(line), "SS-SRC", "Mod.cs does not register " + line);
        }

        private static string Root()
        {
            string dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "mod", "SkiResortMod", "Mod.cs")))
                dir = Path.GetDirectoryName(dir);
            return dir ?? throw new DirectoryNotFoundException("no repo root above " + AppContext.BaseDirectory);
        }
    }
}
