// SF-1..SF-8: SkiFaultBook, what follows a fault of our own code at one skier or one lift. A small hill (guests walk in, ride, come off
// at the top, ski down, eat) runs the same guards as the systems, with faults injected at each place: one guest leaves alone and once,
// the others ski on; a guest that fails twice, or five faults in a game day, stop everybody; one new try, then off until the next load.
// SF-SRC: the systems hold a guard at each of those places, and no guard sits in a Burst job.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SkiFaultTests
    {
        private enum At { Street, Line, Chair, Trail, Lodge }

        private sealed class Guest
        {
            public long Body, Citizen, Lift;
            public At At = At.Street;
            public int Releases, Taken;
        }

        /// <summary>The systems' loops in small: one guard per guest, the full stop outside.</summary>
        private sealed class Hill : IFaultHill
        {
            public readonly SkiFaultBook Book = new SkiFaultBook();
            public readonly List<Guest> Guests = new List<Guest>();
            public readonly List<string> Log = new List<string>();
            public readonly HashSet<long> Heal = new HashSet<long>();
            public readonly HashSet<long> ClosedLifts = new HashSet<long>();
            public Func<string, Guest, bool> Fault = (site, g) => false;
            public Func<string, long, bool> LiftFault = (site, lift) => false;
            public bool HealBroken;
            public bool LunchOff, TrailsOff, AllOff;
            public uint Now = 1000;

            public Hill(int n)
            {
                for (int i = 1; i <= n; i++)
                    Guests.Add(new Guest { Body = SkiFaultBook.Key(i, 1), Citizen = SkiFaultBook.Key(1000 + i, 1), Lift = SkiFaultBook.Key(i % 2 == 0 ? 90 : 91, 1) });
            }

            public int Held => Guests.Count(g => g.At != At.Street);
            private Guest Of(long body) => Guests.First(g => g.Body == body);

            public void Free(long person)
            {
                Guest g = Of(person);
                Try("release", g);
                if (g.At != At.Street)
                    g.Releases++;
                g.At = At.Street;
            }

            public void Drop(long person) { }

            public void LeaveToHeal(long person)
            {
                if (HealBroken)
                    throw new InvalidOperationException("no heal");
                Heal.Add(person);
            }

            public void FreeLift(long lift)
            {
                if (LiftFault("lift release", lift))
                    throw new InvalidOperationException("injected at lift release");
                ClosedLifts.Add(lift);
                foreach (Guest g in Guests.Where(g => g.Lift == lift && g.At != At.Street && g.At != At.Lodge))
                    SkiFaultBook.Out(g.Body, this);
            }

            public void Error(string line) => Log.Add(line);

            private void Try(string site, Guest g)
            {
                if (Fault(site, g))
                    throw new InvalidOperationException("injected at " + site);
            }

            private void Guard(string site, Guest g, FaultPart part, Action body)
            {
                try
                {
                    Try(site, g);
                    body();
                }
                catch (Exception e)
                {
                    if (!Book.PutOut(part, g.Body, g.Citizen, site, e, Now, this))
                        throw;
                }
            }

            private void Stop(FaultPart part, Exception e)
            {
                string next = Book.Stop(part, Now);
                Log.Add(ErrorLatch.Line("Stop " + part, next, e));
                foreach (Guest g in Guests.Where(g => g.At != At.Street && (part == FaultPart.Riders || g.At == At.Trail)))
                    SkiFaultBook.Out(g.Body, this);
            }

            /// <summary>One frame: every guest moves one place on.</summary>
            public void Step()
            {
                Now += 64;
                foreach (long p in Heal)
                    Of(p).At = At.Street;
                Heal.Clear();
                AllOff = Book.Stopped(FaultPart.Riders) && !Book.Retry(FaultPart.Riders, Now, Held == 0);
                TrailsOff = Book.Stopped(FaultPart.Skiers) && !Book.Retry(FaultPart.Skiers, Now, Guests.All(g => g.At != At.Trail));
                if (AllOff)
                    return;
                try
                {
                    foreach (long lift in new[] { SkiFaultBook.Key(90, 1), SkiFaultBook.Key(91, 1) })
                    {
                        if (Book.IsLiftOut(lift))
                            continue;
                        try
                        {
                            if (LiftFault("lift", lift))
                                throw new InvalidOperationException("injected at lift");
                            foreach (Guest g in Guests.Where(g => g.Lift == lift).ToList())
                                Move(g);
                        }
                        catch (Exception e)
                        {
                            if (!Book.PutLiftOut(lift, "lift", e, Now, this))
                                throw;
                        }
                    }
                }
                catch (Exception e)
                {
                    Stop(FaultPart.Riders, e);
                }
            }

            private void Move(Guest g)
            {
                switch (g.At)
                {
                    case At.Street:
                        if (Book.IsOut(g.Body, g.Citizen))
                            return;
                        Guard("intake", g, FaultPart.Riders, () => { g.At = At.Line; g.Taken++; });
                        break;
                    case At.Line:
                        Guard("ride", g, FaultPart.Riders, () => g.At = At.Chair);
                        break;
                    case At.Chair:
                        Skier(() => Guard("top", g, FaultPart.Skiers, () => g.At = TrailsOff ? At.Street : At.Trail));
                        break;
                    case At.Trail:
                        Skier(() => Guard("trail", g, FaultPart.Skiers, () => g.At = LunchOff ? At.Line : At.Lodge));
                        break;
                    case At.Lodge:
                        try
                        {
                            Guard("lodge", g, FaultPart.Lunch, () => g.At = At.Line);
                        }
                        catch (Exception e)
                        {
                            LunchOff = true;
                            Log.Add(ErrorLatch.Line("Lunch", " off", e));
                        }
                        break;
                }
            }

            private void Skier(Action body)
            {
                try
                {
                    body();
                }
                catch (Exception e)
                {
                    TrailsOff = true;
                    Stop(FaultPart.Skiers, e);
                }
            }

            public void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                    Step();
            }
        }

        private static Func<string, Guest, bool> Once(string site, int index)
        {
            bool done = false;
            return (s, g) => !done && s == site && SkiFaultBook.IndexOf(g.Body) == index && (done = true);
        }

        private static bool Stacked(string line) =>
            line.StartsWith("!!! ", StringComparison.Ordinal) && line.Contains(" EXCEPTION") && line.Contains("InvalidOperationException: injected at") &&
            line.Contains(" at ResortBatch.SkiFaultTests");

        public static void Run(Func<bool, string, string, bool> check)
        {
            OneBadGuest(check);
            ReleaseFails(check);
            Twice(check);
            Many(check);
            Lifts(check);
            Retry(check);
            Load(check);
            Source(check);
        }

        // SF-1: a fault at each place, one guest out alone, one line, never taken again, the others go on
        private static void OneBadGuest(Func<bool, string, string, bool> check)
        {
            foreach (string site in new[] { "intake", "ride", "top", "trail", "lodge" })
            {
                var h = new Hill(10) { };
                h.Fault = Once(site, 3);
                h.Run(40);
                Guest bad = h.Guests[2];
                int taken = bad.Taken;
                h.Run(40);
                check(bad.At == At.Street && bad.Taken == taken && bad.Releases == (site == "intake" ? 0 : 1), "SF-1a",
                      $"{site}: guest 3 is out, released {bad.Releases} time(s), taken {bad.Taken} time(s) and never again");
                check(h.Held == 9 && h.Book.State == SkiingOff.On && !h.LunchOff, "SF-1b", $"{site}: the other nine ski on ({h.Held}), nothing is off");
                check(h.Log.Count == 1 && Stacked(h.Log[0]) && h.Log[0].Contains($"\"{site}\"") && h.Log[0].Contains("guest 3:1"), "SF-1c",
                      $"{site}: one line with the place, the guest and the stack ({h.Log.Count})");
            }
        }

        // SF-2: the release of the bad guest throws too: both stacks in the log, the heal frees it, the others go on
        private static void ReleaseFails(Func<bool, string, string, bool> check)
        {
            foreach (string site in new[] { "ride", "top", "trail", "lodge" })
            {
                var h = new Hill(10);
                Func<string, Guest, bool> first = Once(site, 3), second = Once("release", 3);
                h.Fault = (s, g) => first(s, g) || second(s, g);
                h.Run(40);
                check(h.Guests[2].At == At.Street && h.Held == 9 && h.Book.State == SkiingOff.On, "SF-2a", $"{site} + release: the heal frees guest 3, nine ski on");
                check(h.Log.Count == 2 && h.Log.All(Stacked) && h.Log[1].Contains("injected at release"), "SF-2b", $"{site} + release: two faults, two lines ({h.Log.Count})");
            }
            var broken = new Hill(4) { HealBroken = true };
            Func<string, Guest, bool> f1 = Once("ride", 3), f2 = Once("release", 3);
            broken.Fault = (s, g) => f1(s, g) || f2(s, g);
            bool threw = false;
            try { broken.Run(5); } catch (Exception) { threw = true; }
            check(!threw && broken.Log.Count == 2, "SF-2c", "a heal that throws as well never leaves the guard");
        }

        // SF-3: the same guest fails twice (a new creature of the same citizen counts as the same): the full stop, one line for it
        private static void Twice(Func<bool, string, string, bool> check)
        {
            var h = new Hill(1);
            long body = SkiFaultBook.Key(7, 1), again = SkiFaultBook.Key(8, 4), citizen = SkiFaultBook.Key(70, 1);
            h.Guests.Clear();
            h.Guests.Add(new Guest { Body = body, Citizen = citizen });
            h.Guests.Add(new Guest { Body = again, Citizen = citizen, At = At.Chair });
            Exception e1 = Thrown("one"), e2 = Thrown("two");
            bool first = h.Book.PutOut(FaultPart.Riders, body, citizen, "ride", e1, 100, h);
            check(first && h.Book.IsOut(again, citizen) && !h.Book.IsOut(again, 0L), "SF-3a", "after one fault the citizen's next creature is out as well");
            bool second = h.Book.PutOut(FaultPart.Riders, again, citizen, "ride", e2, 200, h);
            check(!second && h.Guests[1].At == At.Street, "SF-3b", "the second fault asks for the full stop, the guest is released all the same");
            check(!h.Book.PutOut(FaultPart.Riders, again, citizen, "outer", e2, 200, h) && !h.Book.PutLiftOut(5, "outer", e2, 200, h) && !h.Book.IsLiftOut(5), "SF-3c",
                  "an outer guard passes the same exception on: no lift is blamed for it");
            check(h.Log.Count == 1, "SF-3d", $"the stop's own line logs the second stack ({h.Log.Count} so far)");
        }

        private static Exception Thrown(string text)
        {
            try { throw new InvalidOperationException("injected at " + text); }
            catch (Exception e) { return e; }
        }

        // SF-4: the fifth fault of one part in a game day stops everybody; the same number over more days does not
        private static void Many(Func<bool, string, string, bool> check)
        {
            var h = new Hill(20);
            var bad = new HashSet<long>();
            h.Fault = (s, g) => s == "ride" && bad.Count < 5 && bad.Add(g.Body);
            h.Run(3);
            check(h.Book.State == SkiingOff.AllForNow && h.Held == 0, "SF-4a", $"five bad guests in a day: everybody is released ({h.Held} held, state {h.Book.State})");
            check(h.Log.Count == 5 && h.Log.All(Stacked), "SF-4b", $"four lines for guests, one for the stop ({h.Log.Count})");

            var slow = new Hill(0);
            bool all = true;
            for (int i = 1; i <= 12; i++)
            {
                slow.Guests.Add(new Guest { Body = i, Citizen = 100 + i, At = At.Chair });
                all &= slow.Book.PutOut(FaultPart.Riders, i, 100 + i, "ride", Thrown("ride"), unchecked(uint.MaxValue - 400000u + (uint)i * (SkiFaultBook.DayFrames / 3u)), slow);
            }
            check(all && slow.Book.State == SkiingOff.On && slow.Log.Count == 12, "SF-4c", "three faults a day for four days (over the frame counter's wrap): no stop");

            var parts = new Hill(0);
            all = true;
            for (int i = 1; i <= 12; i++)
            {
                parts.Guests.Add(new Guest { Body = i, At = At.Chair });
                all &= parts.Book.PutOut((FaultPart)(i % 3), i, 0, "x", Thrown("x"), 10, parts);
            }
            check(all, "SF-4d", "each part counts its own faults");

            var trails = new Hill(20);
            var fell = new HashSet<long>();
            trails.Fault = (s, g) => s == "trail" && fell.Count < 5 && fell.Add(g.Body);
            trails.Run(6);
            check(trails.Book.State == SkiingOff.TrailsForNow && trails.Guests.All(g => g.At != At.Trail) && !trails.AllOff, "SF-4e",
                  $"five faults on the way down: only the way down stops ({trails.Book.State})");

            var lunch = new Hill(20);
            var ate = new HashSet<long>();
            lunch.Fault = (s, g) => s == "lodge" && ate.Count < 5 && ate.Add(g.Body);
            lunch.Run(12);
            check(lunch.LunchOff && lunch.Book.State == SkiingOff.On && lunch.Held == 15, "SF-4f", $"five faults at lunch: only the lunch break ends ({lunch.Held} ski on)");
        }

        // SF-5: one lift
        private static void Lifts(Func<bool, string, string, bool> check)
        {
            var h = new Hill(10);
            long lift = SkiFaultBook.Key(90, 1);
            bool thrown = false;
            h.LiftFault = (s, l) => s == "lift" && l == lift && h.Now > 1200 && !thrown && (thrown = true);
            h.Run(40);
            check(h.Book.IsLiftOut(lift) && h.ClosedLifts.Count == 1 && h.Guests.Where(g => g.Lift == lift).All(g => g.At == At.Street), "SF-5a", "the lift is out, its riders are released");
            check(h.Held == 5 && h.Book.State == SkiingOff.On && h.Log.Count == 1 && Stacked(h.Log[0]) && h.Log[0].Contains("station 90:1"), "SF-5b", "the other lift goes on, one line");
            check(h.Guests.All(g => !h.Book.IsOut(g.Body, g.Citizen)), "SF-5c", "its riders are no bad guests: another lift may take them");

            var hard = new Hill(4);
            hard.LiftFault = (s, l) => l == lift;
            hard.Run(1);
            check(hard.Book.State == SkiingOff.AllForNow && hard.Log.Count == 3 && hard.Log.All(Stacked), "SF-5d", $"a lift whose release throws too: the full stop, every stack logged ({hard.Log.Count})");
        }

        // SF-6: the stop, one new try when nobody is left seated, then off until the next load
        private static void Retry(Func<bool, string, string, bool> check)
        {
            var b = new SkiFaultBook();
            uint at = uint.MaxValue - 100u;   // over the wrap
            string text = b.Stop(FaultPart.Riders, at);
            check(text.Contains("6 game hours") && b.State == SkiingOff.AllForNow, "SF-6a", "the first stop says when it tries again: " + text);
            check(!b.RetryDue(FaultPart.Riders, unchecked(at + SkiFaultBook.RetryAfterFrames - 1u)) && b.RetryDue(FaultPart.Riders, unchecked(at + SkiFaultBook.RetryAfterFrames)), "SF-6b",
                  "due after a quarter of a game day, not before");
            uint due = unchecked(at + SkiFaultBook.RetryAfterFrames);
            check(!b.Retry(FaultPart.Riders, due, false) && b.Stopped(FaultPart.Riders) && !b.RetryDue(FaultPart.Riders, due + 1u) &&
                  b.RetryDue(FaultPart.Riders, due + SkiFaultBook.RetryCheckFrames), "SF-6c", "somebody still sits on a vehicle of ours: it waits and asks again");
            check(b.Retry(FaultPart.Riders, due + SkiFaultBook.RetryCheckFrames, true) && b.State == SkiingOff.On, "SF-6d", "nobody left: skiing is on again");
            text = b.Stop(FaultPart.Riders, 5000);
            check(text == "off until the next load" && b.State == SkiingOff.AllThisLoad && !b.RetryDue(FaultPart.Riders, 5000 + 3 * SkiFaultBook.RetryAfterFrames), "SF-6e", "the second stop is final");
            b.Stop(FaultPart.Skiers, 6000);
            check(b.State == SkiingOff.AllThisLoad && b.RetryDue(FaultPart.Skiers, 6000 + SkiFaultBook.RetryAfterFrames), "SF-6f", "the parts retry on their own, the hub names the worse one");

            var h = new Hill(10);
            bool once = false;
            h.LiftFault = (s, l) => false;
            h.Fault = (s, g) => false;
            h.Run(5);
            h.Book.PutOut(FaultPart.Riders, h.Guests[0].Body, h.Guests[0].Citizen, "ride", Thrown("ride"), h.Now, h);
            h.Fault = (s, g) => !once && s == "ride" && (once = true);
            for (int i = 0; i < 4; i++)   // four more bad guests: the fifth fault of the day stops the hill, no fault stays armed
            {
                once = false;
                h.Run(6);
            }
            check(h.AllOff && h.Held == 0, "SF-7a", "the hill is stopped");
            h.Run((int)(SkiFaultBook.RetryAfterFrames / 64u) + 6);
            int ski = h.Held;
            check(!h.AllOff && ski == 5 && h.Guests[0].At == At.Street, "SF-7b", $"after the pause the good guests ski again ({ski}), the bad ones stay out");
        }

        private static void Load(Func<bool, string, string, bool> check)
        {
            var h = new Hill(3);
            h.Book.PutOut(FaultPart.Riders, h.Guests[0].Body, h.Guests[0].Citizen, "ride", Thrown("ride"), 10, h);
            h.Book.PutLiftOut(9, "lift", Thrown("lift"), 10, h);
            h.Book.Stop(FaultPart.Riders, 10);
            h.Book.OnLoad();
            check(h.Book.State == SkiingOff.On && h.Book.PersonsOut == 0 && h.Book.LiftsOut == 0 && !h.Book.IsOut(h.Guests[0].Body, h.Guests[0].Citizen) && !h.Book.IsLiftOut(9), "SF-8a",
                  "a load forgets everything");
            Exception e = Thrown("x");
            check(h.Book.FirstTime(e) && !h.Book.FirstTime(e) && h.Book.FirstTime(Thrown("y")), "SF-8b", "a fault that comes back in every pass is written once, another one again");
            long key = SkiFaultBook.Key(-3, int.MinValue + 5);
            check(SkiFaultBook.IndexOf(key) == -3 && SkiFaultBook.VersionOf(key) == int.MinValue + 5, "SF-8c", "the key keeps index and version");
            check((int)SkiingOff.AllForNow == 1 && (int)SkiingOff.AllThisLoad == 2 && (int)SkiingOff.TrailsForNow == 3 && (int)SkiingOff.TrailsThisLoad == 4, "SF-8d", "the hub's numbers");
        }

        private static void Source(Func<bool, string, string, bool> check)
        {
            const string dir = "mod/SkiResortMod/Systems/";
            string all = string.Concat(Directory.GetFiles(dir, "SkiRiderSystem*.cs").Concat(Directory.GetFiles(dir, "SkiCarrierSystem*.cs")).Select(File.ReadAllText));
            foreach (string site in new[] { "carrier gone", "boarding", "off at the base", "off a closed tram", "off under a blocked top", "off at the top", "sweep", "power", "load",
                                            "line", "family intake", "intake", "ride down", "line at the top", "load gate", "way home", "walking group", "walk start" })
                check(Regex.IsMatch(all, @"PutOut\([^;\n]*""" + site + "\", e"), "SF-SRC", $"a guard around one guest at \"{site}\"");
            foreach (string site in new[] { "trail", "slide" })
                check(all.Contains($"\"{site}\", e);"), "SF-SRC", $"a guard around one skier at \"{site}\"");
            foreach (string site in new[] { "lift", "blocked top", "power", "line layout" })
                check(Regex.IsMatch(all, @"PutLiftOut\([^;\n]*""" + site + "\", e"), "SF-SRC", $"a guard around one lift at \"{site}\"");
            foreach (string site in new[] { "intake", "ride", "top", "trail", "lodge", "line", "lift", "release", "unknown" })
                check(all.Contains($"FaultAt(\"{site}\");"), "SF-SRC", $"the bridge can throw at \"{site}\"");
            check(Regex.IsMatch(all, @"!IsFaultGuest\(c\)"), "SF-SRC", "CanSeat refuses a guest that failed");
            string load = File.ReadAllText(dir + "SkiRiderSystem.cs");
            check(Regex.Matches(load, @"m_Faults\.OnLoad\(\);").Count == 2, "SF-SRC", "the book is cleared at the preload and at the load only");
            foreach (Match job in Regex.Matches(all, @"\n( +)(?:private|internal|public) struct \w+ : IJob\w*[\s\S]*?\n\1\}"))
                check(!job.Value.Contains("catch ("), "SF-SRC", "no catch in a job: " + job.Value.Trim().Split('\n')[0]);
        }
    }
}
