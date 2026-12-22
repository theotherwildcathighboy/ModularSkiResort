// LN-1..LN-12: the saved lift numbers of a ski area (LiftNumberRule.cs). A small world of stations and lifts stands in for the entities: each
// Pass builds the rule's entries, applies the writes and returns the numbers, as LiftNumberSystem does. Every Pass also checks that a
// second pass writes nothing and that no two lifts of one area share a number. The case list is above Run.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;

namespace ResortBatch
{
    internal static class LiftNumberTests
    {
        private sealed class Station
        {
            public bool Has, Complete;
            public int Sign, Number, Partner;
        }

        private sealed class Lift
        {
            public int Id, Sign, Base, Top;     // 0 = none
            public float TopY;
            public bool Complete = true;
        }

        private sealed class World
        {
            public readonly Dictionary<int, Station> Stations = new Dictionary<int, Station>();
            public readonly List<Lift> Lifts = new List<Lift>();
            public int Writes;

            public Lift Add(int id, int sign, int b, int t, float topY, bool complete = true)
            {
                if (b != 0 && !Stations.ContainsKey(b)) Stations[b] = new Station();
                if (t != 0 && !Stations.ContainsKey(t)) Stations[t] = new Station();
                var l = new Lift { Id = id, Sign = sign, Base = b, Top = t, TopY = topY, Complete = complete };
                Lifts.Add(l);
                return l;
            }

            /// <summary>A save and a load: references to entities that are gone become null (LiftNumberSystem sees Entity.Null).</summary>
            public void Reload(params int[] liveSigns)
            {
                foreach (Station s in Stations.Values)
                {
                    if (!Stations.ContainsKey(s.Partner)) s.Partner = 0;
                    if (!liveSigns.Contains(s.Sign)) s.Sign = 0;
                }
            }

            public Dictionary<int, int> Pass(Func<bool, string, string, bool> check, string where)
            {
                Dictionary<int, int> a = Once(true);
                int wrote = Writes;
                Dictionary<int, int> b = Once(false);
                check(Writes == 0 && a.All(kv => b[kv.Key] == kv.Value), where, "a second pass over the same world writes " + Writes + " number(s) or shows others");
                check(Lifts.Select(l => (l.Sign, a[l.Id])).Distinct().Count() == Lifts.Count && a.Values.All(n => n >= 1), where, "two lifts of one area share a number, or one has none");
                Writes = wrote;
                return a;
            }

            private Dictionary<int, int> Once(bool apply)
            {
                var entries = new List<LiftNumberRule.Entry>();
                foreach (Lift l in Lifts)
                {
                    bool b = Stations.ContainsKey(l.Base), t = Stations.ContainsKey(l.Top);
                    entries.Add(new LiftNumberRule.Entry
                    {
                        Id = Ref(l.Id), Sign = Ref(l.Sign), Base = b ? Ref(l.Base) : EntityRef.Null, Top = t ? Ref(l.Top) : EntityRef.Null,
                        BaseShared = b && Lifts.Count(x => x.Base == l.Base) > 1, TopShared = t && Lifts.Count(x => x.Top == l.Top) > 1,
                        Complete = l.Complete, TopTipY = t ? l.TopY : float.NaN, BaseHold = Hold(l.Base), TopHold = Hold(l.Top),
                    });
                }
                var writes = new List<LiftNumberRule.Write>();
                var numbers = new List<int>();
                LiftNumberRule.Assign(entries, writes, numbers);
                Writes = writes.Count;
                if (apply)
                    foreach (LiftNumberRule.Write w in writes)
                        Stations[w.Station.Index] = new Station { Has = true, Sign = w.Sign.Index, Number = w.Number, Partner = w.Partner.Index, Complete = w.Complete };
                var result = new Dictionary<int, int>();
                for (int i = 0; i < Lifts.Count; i++)
                    result[Lifts[i].Id] = numbers[i];
                return result;
            }

            private LiftNumberRule.Hold Hold(int station)
            {
                if (!Stations.TryGetValue(station, out Station s) || !s.Has)
                    return default;
                return new LiftNumberRule.Hold { Has = true, Sign = Ref(s.Sign), Partner = Ref(s.Partner), Number = s.Number, Complete = s.Complete };
            }
        }

        private static EntityRef Ref(int id) => id == 0 ? EntityRef.Null : new EntityRef(id, 1);

        private const int A = 900, B = 901, C = 902;   // signs

        /// <summary>Three lifts in area A, numbered 1 (top 1700), 2 (1600), 3 (1500).</summary>
        private static World Three(Func<bool, string, string, bool> check)
        {
            var w = new World();
            w.Add(13, A, 13, 23, 1500f);
            w.Add(11, A, 11, 21, 1700f);
            w.Add(12, A, 12, 22, 1600f);
            w.Pass(check, "LN setup");
            return w;
        }

        private static string Text(Dictionary<int, int> n) => string.Join(", ", n.Select(kv => kv.Key + "=" + kv.Value));

        //   LN-1  an old save's first pass gives the height ranks the hub showed (SkiResortAggregate.LiftOrdinals)
        //   LN-2  a new lift, the highest one too, takes the lowest free number and moves no other lift
        //   LN-3  a bulldozed lift frees its number, the next new lift takes it
        //   LN-4  a top or base station bulldozed and built again: the lift keeps its number, also across a save and with a lone new station waiting
        //   LN-5  a base station two lifts share: each keeps its own number, also when one of the two tops is built again
        //   LN-6  relinked: keeps the number when it is free there, else the lowest free one; the area's own lifts never move
        //   LN-7  the Welcome Sign bulldozed and built again: every lift keeps its number
        //   LN-8  a copied station with the component: the original keeps the number
        //   LN-9  a lift with no live station: a number after all others, nothing saved
        //   LN-10 a lift built before any sign keeps its number when the sign comes
        //   LN-11 two complete lifts lose their lines and are paired crosswise as lone stations: both get their own numbers back
        //   LN-12 LiftNumberSystem runs at Modification4B after the census (paused too), and the stats rows take its numbers
        public static void Run(Func<bool, string, string, bool> check)
        {
            void Want(Dictionary<int, int> got, string where, string what, params int[] pairs)
            {
                bool ok = true;
                for (int i = 0; i < pairs.Length; i += 2)
                    ok &= got.TryGetValue(pairs[i], out int n) && n == pairs[i + 1];
                check(ok, where, what + ": got " + Text(got));
            }

            // LN-1 the old rule itself is the reference: ties, a lift without a top, an unlinked one and a second area
            var old = new World();
            old.Add(10, A, 10, 110, 1700f);
            old.Add(5, A, 5, 105, 1650f);
            old.Add(3, 0, 3, 0, 0f, complete: false);
            old.Add(4, A, 4, 0, 0f, complete: false);
            old.Add(7, A, 7, 107, 1700f);
            old.Add(99, B, 99, 199, 1200f);
            var lifts = new List<SkiResortAggregate.LiftIn>();
            foreach (Lift l in old.Lifts)
                lifts.Add(new SkiResortAggregate.LiftIn { Resort = l.Sign == A ? 0 : l.Sign == B ? 1 : -1, Id = Ref(l.Id), TopTipY = l.Top != 0 ? l.TopY : float.NaN });
            var ranks = new List<int>();
            SkiResortAggregate.LiftOrdinals(lifts, new List<int>(), ranks);
            Dictionary<int, int> seeded = old.Pass(check, "LN-1");
            for (int i = 0; i < old.Lifts.Count; i++)
                check(seeded[old.Lifts[i].Id] == ranks[i], "LN-1", "lift " + old.Lifts[i].Id + " seeded " + seeded[old.Lifts[i].Id] + ", the height rank was " + ranks[i]);
            check(old.Stations[107].Has && old.Stations[7].Number == 1 && old.Stations[7].Partner == 107 && old.Stations[107].Complete, "LN-1", "both stations hold the number and name each other");

            // LN-2 / LN-3
            World w = Three(check);
            w.Add(14, A, 14, 24, 2500f);
            Want(w.Pass(check, "LN-2"), "LN-2", "the new highest lift is Lift 4, no other moves", 11, 1, 12, 2, 13, 3, 14, 4);
            w.Lifts.RemoveAll(l => l.Id == 12);
            w.Stations.Remove(12);
            w.Stations.Remove(22);
            Want(w.Pass(check, "LN-3"), "LN-3", "a bulldozed lift moves no other", 11, 1, 13, 3, 14, 4);
            w.Add(15, A, 15, 25, 900f);
            Want(w.Pass(check, "LN-3"), "LN-3", "the next new lift fills the gap", 11, 1, 15, 2, 13, 3, 14, 4);

            // LN-4 the top, then the base, with a save in between; the new station waits alone first
            foreach (bool reload in new[] { false, true })
            {
                w = Three(check);
                Lift two = w.Lifts.Find(l => l.Id == 12);
                w.Stations.Remove(22);
                two.Complete = false;
                Want(w.Pass(check, "LN-4"), "LN-4", "the lift without its top keeps 2", 11, 1, 12, 2, 13, 3);
                if (reload) w.Reload(A);
                w.Add(32, A, 0, 32, 1650f, complete: false);
                Want(w.Pass(check, "LN-4"), "LN-4", "the lone new top waits as 4", 11, 1, 12, 2, 13, 3, 32, 4);
                w.Lifts.RemoveAll(l => l.Id == 32);
                two.Top = 32;
                two.Complete = true;
                Want(w.Pass(check, "LN-4"), "LN-4", "the lift with its new top is still 2", 11, 1, 12, 2, 13, 3);
                w.Stations.Remove(12);
                two.Complete = false;
                two.Id = 32;
                w.Pass(check, "LN-4");
                if (reload) w.Reload(A);
                w.Add(42, A, 42, 0, 0f, complete: false);
                w.Pass(check, "LN-4");
                w.Lifts.RemoveAll(l => l.Id == 42);
                two.Base = two.Id = 42;
                two.Complete = true;
                Want(w.Pass(check, "LN-4"), "LN-4", "the lift with its new base is still 2", 11, 1, 42, 2, 13, 3);
                check(w.Stations[42].Number == 2 && w.Stations[32].Number == 2, "LN-4", "both stations hold 2 again");
            }

            // LN-4 with a lower number free: the lone new top takes 1, the lift that had 3 stays 3
            w = Three(check);
            w.Lifts.RemoveAll(l => l.Id == 11);
            w.Stations.Remove(11);
            w.Stations.Remove(21);
            Lift three = w.Lifts.Find(l => l.Id == 13);
            w.Stations.Remove(23);
            three.Complete = false;
            w.Add(33, A, 0, 33, 1650f, complete: false);
            Want(w.Pass(check, "LN-4"), "LN-4", "the lone new top waits as 1", 33, 1, 12, 2, 13, 3);
            w.Lifts.RemoveAll(l => l.Id == 33);
            three.Top = 33;
            three.Complete = true;
            Want(w.Pass(check, "LN-4"), "LN-4", "the lift keeps 3, not the waiting station's 1", 12, 2, 13, 3);

            // LN-5 (row ids stand for the rows: two rows of one base have one census id, so the test uses its own)
            w = Three(check);
            w.Add(50, A, 11, 51, 2000f);
            Want(w.Pass(check, "LN-5"), "LN-5", "a second lift from base 11 is 4", 11, 1, 50, 4, 12, 2, 13, 3);
            w.Reload(A);
            Want(w.Pass(check, "LN-5"), "LN-5", "the same after a load", 11, 1, 50, 4);
            w.Stations.Remove(21);
            Lift one = w.Lifts.Find(l => l.Id == 11);
            one.Complete = false;
            w.Pass(check, "LN-5");
            w.Stations[61] = new Station();
            one.Top = 61;
            one.Complete = true;
            Want(w.Pass(check, "LN-5"), "LN-5", "the first lift's top built again: both keep their numbers", 11, 1, 50, 4, 12, 2, 13, 3);
            w.Lifts.Remove(one);
            w.Stations.Remove(61);
            Want(w.Pass(check, "LN-5"), "LN-5", "the first lift gone: the second keeps 4", 50, 4, 12, 2, 13, 3);

            // LN-6
            w = Three(check);
            w.Add(71, B, 71, 81, 1000f);
            w.Pass(check, "LN-6");
            w.Lifts.Find(l => l.Id == 13).Sign = B;
            Want(w.Pass(check, "LN-6"), "LN-6", "3 is free in the other area", 71, 1, 13, 3);
            w.Lifts.Find(l => l.Id == 11).Sign = B;
            Want(w.Pass(check, "LN-6"), "LN-6", "1 is taken there: the lowest free one, the area's own lift keeps 1", 71, 1, 11, 2, 13, 3, 12, 2);

            // LN-7 (the lifts have no sign for a while), with and without a save
            foreach (bool reload in new[] { false, true })
            {
                w = Three(check);
                w.Lifts.RemoveAll(l => l.Id == 11);
                w.Stations.Remove(11);
                w.Stations.Remove(21);
                foreach (Lift l in w.Lifts) l.Sign = 0;
                Want(w.Pass(check, "LN-7"), "LN-7", "no sign: the numbers stay", 12, 2, 13, 3);
                if (reload) w.Reload();
                w.Pass(check, "LN-7");
                foreach (Lift l in w.Lifts) l.Sign = C;
                Want(w.Pass(check, "LN-7"), "LN-7", "the new sign: the numbers stay", 12, 2, 13, 3);
            }

            // LN-8 a copy of base 12 and top 22 with their components, the copy with the lower ids
            w = Three(check);
            w.Stations[1] = new Station { Has = true, Sign = A, Number = 2, Partner = 22, Complete = true };
            w.Stations[2] = new Station { Has = true, Sign = A, Number = 2, Partner = 12, Complete = true };
            w.Add(1, A, 1, 2, 1900f);
            Want(w.Pass(check, "LN-8"), "LN-8", "the copy takes 4", 12, 2, 1, 4);

            // LN-9
            w = Three(check);
            w.Lifts.Add(new Lift { Id = 6, Sign = A, Complete = false });
            w.Add(14, A, 14, 24, 2500f);
            Want(w.Pass(check, "LN-9"), "LN-9", "the line without stations comes after the new lift", 14, 4, 6, 5);

            // LN-10
            w = new World();
            w.Add(11, 0, 11, 21, 1500f);
            w.Pass(check, "LN-10");
            w.Add(12, 0, 12, 22, 1800f);
            Want(w.Pass(check, "LN-10"), "LN-10", "no sign yet: in build order", 11, 1, 12, 2);
            foreach (Lift l in w.Lifts) l.Sign = A;
            Want(w.Pass(check, "LN-10"), "LN-10", "the sign comes", 11, 1, 12, 2);

            // LN-11 lifts 11 (1) and 12 (2): lines gone, the hub pairs 11 with 22 and 12 with 21
            foreach (bool reload in new[] { false, true })
            {
                w = Three(check);
                w.Lifts.RemoveAll(l => l.Id != 13);
                w.Add(22, A, 11, 22, 1600f, complete: false);
                w.Add(21, A, 12, 21, 1700f, complete: false);
                w.Pass(check, "LN-11");
                if (reload) w.Reload(A);
                w.Pass(check, "LN-11");
                w.Lifts.RemoveAll(l => l.Id != 13);
                w.Add(11, A, 11, 21, 1700f);
                w.Add(12, A, 12, 22, 1800f);
                Want(w.Pass(check, "LN-11"), "LN-11", "each line drawn again has its own number", 11, 1, 12, 2, 13, 3);
            }

            // LN-12
            string mod = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Mod.cs"));
            string stats = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiResortStatsSystem.cs"));
            check(mod.Contains("updateSystem.UpdateAfter<LiftNumberSystem, LiftCensusSystem>(SystemUpdatePhase.Modification4B);"), "LN-12", "LiftNumberSystem is not at Modification4B after LiftCensusSystem");
            check(stats.Contains("m_LiftNumbers.NumbersNow(m_LiftOrdinals)"), "LN-12", "the hub's lift rows no longer take their numbers from LiftNumberSystem");
        }
    }
}
