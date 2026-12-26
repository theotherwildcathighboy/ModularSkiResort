// SafeSaveBook on a small city with guests on shared chairs, a fault planted at every step of a save in turn.
//   SS-1 what the save sees: every guest of ours getting off, without its tags; after the save the city is as before.
//   SS-2 a fault at any step, once: the city is as before when the save is over, the safe save is off and later saves change nothing.
//   SS-3 a way back that fails for a while: tried again until it is done; one guest that cannot be set back does not hold the others.
//   SS-4 a second save before the way back is done never notes the changed values as the guests' own.
//   SS-5 a guest that is gone meanwhile is no error. SS-6: a later try leaves guests alone who moved on.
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
        private const uint GettingOff = 1u, InVehicle = 0x20u, Ready = 1u, Entering = 8u, Exiting = 0x10u, Failed = 2u, Obsolete = 4u, Stuck = 0x40u;

        private struct Seat
        {
            public SafeSaveValues Values;
            public long Vehicle, Citizen;
            public override string ToString() =>
                $"{Values.BodyFlags},{Values.SeatFlags},{Values.PathState},{Values.Blocker},{Values.BlockerKind},{Vehicle},{Citizen}";
        }

        private sealed class City : ISafeSaveCity
        {
            public readonly Dictionary<long, Seat> Guests = new Dictionary<long, Seat>();
            public readonly HashSet<long> Carts = new HashSet<long>(), Engaged = new HashSet<long>();
            public readonly List<string> Errors = new List<string>();
            public int Step, FailAt = -1, FailCount = 1;
            public long Broken;   // a guest whose own values can never be written
            public bool NoTags;   // no tag can be given

            public City(int n)
            {
                for (int i = 1; i <= n; i++)
                {
                    long chair = 1000 + i / 3;   // chairs with up to three guests
                    Guests[i] = new Seat
                    {
                        Vehicle = chair, Citizen = 5000 + i,
                        Values = new SafeSaveValues
                        {
                            BodyFlags = InVehicle | (i % 2 == 0 ? 0x100u : 0u), SeatFlags = i % 7 == 0 ? Entering : Ready | (i % 4 == 0 ? 2u : 0u),
                            PathState = i % 3 == 0 ? Stuck | Failed : i % 3 == 1 ? 1u : 0u, Blocker = i % 3 == 0 ? 700 + i : 0, BlockerKind = i % 3 == 0 ? 0x103u : 0u,
                        },
                    };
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
                {
                    SafeSaveValues saved = g.Value.Values;
                    saved.BodyFlags |= GettingOff;
                    saved.SeatFlags = (saved.SeatFlags | Ready) & ~(Entering | Exiting);
                    saved.PathState = Obsolete;
                    saved.Blocker = saved.BlockerKind = 0;
                    into.Add(new SafeSaveGuest
                    {
                        Body = g.Key, Vehicle = g.Value.Vehicle, Citizen = g.Value.Citizen, Was = g.Value.Values, Saved = saved,
                        Cart = Carts.Contains(g.Value.Vehicle), Engaged = Engaged.Contains(g.Value.Citizen),
                    });
                }
            }

            public void Write(long body, in SafeSaveValues values)
            {
                Tick();
                if (body == Broken && (values.BodyFlags & GettingOff) == 0)
                    throw new InvalidOperationException("broken guest");
                Seat g = Guests[body];
                SafeSaveValues half = g.Values;
                half.BodyFlags = values.BodyFlags;
                g.Values = half;
                Guests[body] = g;
                Tick();   // a fault between the two flags
                g.Values = values;
                Guests[body] = g;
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
                if (NoTags)
                    throw new InvalidOperationException("no tags");
                foreach (long v in vehicles)
                    Carts.Add(v);
                Tick();
                foreach (long z in citizens)
                    Engaged.Add(z);
            }

            public bool Now(in SafeSaveGuest g, out SafeSaveValues now, out long vehicle, out bool cart, out bool engaged)
            {
                bool there = Guests.TryGetValue(g.Body, out Seat s) && s.Vehicle != 0 && ((s.Values.SeatFlags & Exiting) == 0 || (g.Was.SeatFlags & Exiting) != 0);
                now = s.Values;
                vehicle = s.Vehicle;
                cart = Carts.Contains(g.Vehicle);
                engaged = Engaged.Contains(g.Citizen);
                return there;
            }

            public void Error(string consequence, Exception e) => Errors.Add(consequence);
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            var city = new City(20);
            var book = new SafeSaveBook();
            string before = city.State();
            book.Mark(city);
            check(book.Pending && book.Guests == 20 && book.Vehicles == 7 && book.Citizens == 16, "SS-1", $"noted {book.Guests} guests, {book.Vehicles} vehicles, {book.Citizens} citizens");
            check(city.Guests.Values.All(g => (g.Values.BodyFlags & GettingOff) != 0 && (g.Values.SeatFlags & Ready) != 0) && city.Carts.Count == 0 && city.Engaged.Count == 0, "SS-1",
                "a guest is saved in its seat or with a tag");
            check(city.Guests.Values.All(g => g.Values.PathState == Obsolete && g.Values.Blocker == 0 && g.Values.BlockerKind == 0), "SS-1",
                "a guest is saved with a failed or stuck path or a blocker: the game would delete it");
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
            check(city.Guests.Count(g => (g.Value.Values.BodyFlags & GettingOff) != 0) == 1 && city.Carts.Count == 7 && city.Engaged.Count == 16, "SS-3",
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
            before = city.State();
            book.Mark(city);
            city.NoTags = true;
            book.PutBack(city);
            check(book.Pending && city.State() != before, "SS-4", "the plan of this case is off: nothing is pending");
            book.Mark(city);   // a second save while the way back still fails
            check(book.Pending && book.Guests == 20, "SS-4", "a second save forgot what the guests had");
            city.NoTags = false;
            book.PutBack(city);
            check(!book.Pending && city.State() == before, "SS-4", "the city differs after a second save during a failing way back");

            MovedOn(check);

            city = new City(20);
            book = new SafeSaveBook();
            book.Mark(city);
            city.Guests.Remove(4);
            book.PutBack(city);
            check(!book.Off && city.Guests.Values.All(g => (g.Values.BodyFlags & GettingOff) == 0), "SS-5", "a guest that is gone counts as a fault");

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

        /// <summary>Guests who went on between two tries keep what they have now. The ones still in their seat get their values.</summary>
        private static void MovedOn(Func<bool, string, string, bool> check)
        {
            var city = new City(20);
            var book = new SafeSaveBook();
            var was = new Dictionary<long, Seat>(city.Guests);
            book.Mark(city);
            city.NoTags = true;
            city.Broken = 8;
            book.PutBack(city);
            check(book.Pending && city.Guests[8].Values.BodyFlags != was[8].Values.BodyFlags, "SS-6", "the plan of this case is off");

            Seat other = city.Guests[1], off = city.Guests[2], leaving = city.Guests[3], still = city.Guests[4], path = city.Guests[8];
            other.Vehicle = 2000;                                   // handed to another vehicle
            other.Values.BodyFlags = 0x200u;
            off.Vehicle = 0;                                        // off the hill
            leaving.Values.SeatFlags |= Exiting;                    // the game walks it out
            leaving.Values.BodyFlags = 0u;
            still.Values.BodyFlags |= 0x400u;                       // in its seat, with a flag the save never touched
            path.Values.PathState = 0x20u;                          // its path came back meanwhile
            path.Values.Blocker = 900;
            path.Values.BlockerKind = 0x205u;
            city.Guests[1] = other;
            city.Guests[2] = off;
            city.Guests[3] = leaving;
            city.Guests[4] = still;
            city.Guests[8] = path;
            city.NoTags = false;
            city.Broken = 0;
            book.PutBack(city);
            check(!book.Pending, "SS-6", "guests who moved on keep the way back pending");
            check(city.Guests[1].ToString() == other.ToString() && city.Guests[2].ToString() == off.ToString() &&
                  city.Guests[3].ToString() == leaving.ToString(), "SS-6", "old values were written over a guest who left its seat");
            check(!city.Engaged.Contains(5001) && !city.Engaged.Contains(5002) && !city.Engaged.Contains(5003), "SS-6", "a guest who left its seat got its tag");
            check(city.Guests[4].Values.BodyFlags == (was[4].Values.BodyFlags | 0x400u) && city.Engaged.Contains(5004) && city.Carts.Contains(1001), "SS-6",
                "a guest still in its seat is not back, or lost a flag of its own");
            SafeSaveValues eight = city.Guests[8].Values;
            check(eight.BodyFlags == was[8].Values.BodyFlags && eight.PathState == 0x20u && eight.Blocker == 900 && eight.BlockerKind == 0x205u, "SS-6",
                "an old path or blocker was written over a new one");
            check(!city.Engaged.Contains(5005) && city.Engaged.Contains(5006), "SS-6", "a tag per guest is wrong");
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
