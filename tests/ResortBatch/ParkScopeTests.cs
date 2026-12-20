// The attractiveness recompute's park scope (ParkScope.cs): the replay of the last full park walk must equal a fresh full walk
// whenever the rule allows a replay. PSC-1: the walk's role precedence. PSC-2: model cities with chunk order, swap-back removal and
// archetype moves: every replay equals a fresh walk (order and roles). PSC-3: control: a replay that ignores the order version differs
// (the key is load-bearing). PSC-4: a catalog change walks. PSC-5: Clear / Invalidate. PSC-6: source pins (the system reads Park's order
// version, walks only through WalkPark, and the Stats rebuild reads the scope).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Role = SkiResortMod.Systems.ParkScopeRules.Role;

namespace ResortBatch
{
    public static class ParkScopeTests
    {
        // prefab kinds of the model: 0 a vanilla park, 1 sign, 2 lodge, 3 school, 4 patrol hut, 5 depot
        private sealed class Building
        {
            public EntityRef Id;
            public int Kind;
            public bool Owned, Temp, Deleted;
        }

        /// <summary>A model of the Park query's chunks: one list per archetype (owned, temp, deleted) in archetype creation order. A removal
        /// swaps the last entity into the hole (Unity's chunk removal); a move appends to the target archetype. Every create, destroy and move
        /// bumps the order version (EntityManager.GetComponentOrderVersion semantics).</summary>
        private sealed class City
        {
            public readonly List<int> ArchetypeOrder = new List<int>();
            public readonly Dictionary<int, List<Building>> Chunks = new Dictionary<int, List<Building>>();
            public uint Order = 1;
            public int Catalog = 1;
            public bool SchoolsCount = true;   // the catalog's school set resolved (a catalog change flips it)
            private int m_NextIndex = 1;

            private static int Key(Building b) => (b.Owned ? 1 : 0) | (b.Temp ? 2 : 0) | (b.Deleted ? 4 : 0);

            private List<Building> ListOf(int key)
            {
                if (!Chunks.TryGetValue(key, out List<Building> list))
                {
                    list = new List<Building>();
                    Chunks[key] = list;
                    ArchetypeOrder.Add(key);
                }
                return list;
            }

            public void Create(int kind, bool owned, bool temp)
            {
                var b = new Building { Id = new EntityRef(m_NextIndex++, 1), Kind = kind, Owned = owned, Temp = temp };
                ListOf(Key(b)).Add(b);
                Order++;
            }

            private void RemoveAt(List<Building> list, int i)
            {
                list[i] = list[list.Count - 1];
                list.RemoveAt(list.Count - 1);
            }

            public void Destroy(Random r)
            {
                List<Building> list = AnyList(r);
                if (list == null)
                    return;
                RemoveAt(list, r.Next(list.Count));
                Order++;
            }

            /// <summary>An archetype change: Owner added or removed, a Temp / Deleted tag.</summary>
            public void Retag(Random r)
            {
                List<Building> list = AnyList(r);
                if (list == null)
                    return;
                int i = r.Next(list.Count);
                Building b = list[i];
                RemoveAt(list, i);
                switch (r.Next(3))
                {
                    case 0: b.Owned = !b.Owned; break;
                    case 1: b.Temp = !b.Temp; break;
                    default: b.Deleted = !b.Deleted; break;
                }
                ListOf(Key(b)).Add(b);
                Order++;
            }

            public void CatalogChange()
            {
                SchoolsCount = !SchoolsCount;
                Catalog++;
            }

            private List<Building> AnyList(Random r)
            {
                var nonEmpty = new List<List<Building>>();
                foreach (int k in ArchetypeOrder)
                {
                    if (Chunks[k].Count > 0)
                        nonEmpty.Add(Chunks[k]);
                }
                return nonEmpty.Count == 0 ? null : nonEmpty[r.Next(nonEmpty.Count)];
            }

            /// <summary>The full walk: the query (None Temp, Deleted) in chunk order, classified as the system does.</summary>
            public void Walk(ParkScope<EntityRef> into)
            {
                foreach (int k in ArchetypeOrder)
                {
                    foreach (Building b in Chunks[k])
                    {
                        if (b.Temp || b.Deleted)
                            continue;
                        into.Add(b.Id, ParkScopeRules.Classify(b.Kind == 1, b.Kind == 2, SchoolsCount && b.Kind == 3, b.Kind == 4, b.Kind == 5, b.Owned));
                    }
                }
            }
        }

        private static bool Same(ParkScope<EntityRef> a, ParkScope<EntityRef> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a.BuildingAt(i) != b.BuildingAt(i) || a.RoleAt(i) != b.RoleAt(i))
                    return false;
            }
            return true;
        }

        /// <summary>One recompute: replay when allowed, else a full walk into the record. Returns whether it replayed.</summary>
        private static bool Recompute(City city, ParkScope<EntityRef> scope, bool ignoreOrder)
        {
            if (scope.CanReplay(ignoreOrder ? 0u : city.Order, city.Catalog))
            {
                scope.Replays++;
                return true;
            }
            scope.BeginWalk(ignoreOrder ? 0u : city.Order, city.Catalog);
            city.Walk(scope);
            scope.EndWalk();
            return false;
        }

        /// <summary>Random ops on a model city with a recompute after each; counts the replays that differ from a fresh walk.</summary>
        private static void RunModel(int seed, int ops, bool ignoreOrder, out int replays, out int walks, out int differed)
        {
            var r = new Random(seed);
            var city = new City();
            for (int i = 0; i < 40; i++)
                city.Create(r.Next(6), r.Next(4) == 0, false);
            var scope = new ParkScope<EntityRef>();
            replays = walks = differed = 0;
            for (int op = 0; op < ops; op++)
            {
                int dice = r.Next(100);
                if (dice < 45) { }                                         // no structural change (values, efficiency, positions)
                else if (dice < 60) city.Create(r.Next(6), r.Next(4) == 0, r.Next(5) == 0);
                else if (dice < 75) city.Destroy(r);
                else if (dice < 97) city.Retag(r);
                else city.CatalogChange();
                bool replayed = Recompute(city, scope, ignoreOrder);
                if (replayed)
                {
                    replays++;
                    var fresh = new ParkScope<EntityRef>();
                    city.Walk(fresh);
                    if (!Same(scope, fresh))
                        differed++;
                }
                else
                    walks++;
            }
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            // PSC-1: the walk's precedence (sign, then lodge owned or not, then top-level school / patrol / depot; owned non-lodges are none)
            check(ParkScopeRules.Classify(true, true, true, true, true, true) == Role.Sign, "PSC-1", "a sign prefab wins over every other set");
            check(ParkScopeRules.Classify(false, true, true, false, false, false) == Role.Lodge &&
                  ParkScopeRules.Classify(false, true, false, false, false, true) == Role.LodgeOwned, "PSC-1",
                  "a lodge is a lodge owned or not (owned: live, not top-level)");
            check(ParkScopeRules.Classify(false, false, true, true, true, true) == Role.None, "PSC-1", "an owned school / patrol / depot is not ours");
            check(ParkScopeRules.Classify(false, false, true, true, false, false) == Role.School &&
                  ParkScopeRules.Classify(false, false, false, true, true, false) == Role.Patrol &&
                  ParkScopeRules.Classify(false, false, false, false, true, false) == Role.Depot, "PSC-1", "school, then patrol hut, then depot");
            check(ParkScopeRules.Classify(false, false, false, false, false, false) == Role.None, "PSC-1", "a vanilla park is skipped");

            // PSC-2: every replay equals a fresh walk on model cities (chunk order, swap-back removal, archetype moves)
            int totalReplays = 0, totalWalks = 0, totalDiffered = 0;
            for (int seed = 1; seed <= 12; seed++)
            {
                RunModel(seed, 2000, false, out int replays, out int walks, out int differed);
                totalReplays += replays;
                totalWalks += walks;
                totalDiffered += differed;
            }
            check(totalDiffered == 0 && totalReplays > 5000 && totalWalks > 5000, "PSC-2",
                  $"12 model cities x 2000 ops: {totalReplays} replays, {totalWalks} full walks, {totalDiffered} replay(s) differed from a fresh walk (want 0)");

            // PSC-3: control: without the order version the replay goes stale (so the order key is what makes it exact)
            int staleDiffered = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                RunModel(seed, 500, true, out int _, out int _, out int differed);
                staleDiffered += differed;
            }
            check(staleDiffered > 0, "PSC-3", $"a replay keyed on the catalog only differs from a fresh walk {staleDiffered} time(s): the order version is load-bearing");

            // PSC-4: a catalog change (a set re-resolved) walks even with the order unmoved
            var c4 = new City();
            c4.Create(3, false, false);
            c4.Create(2, false, false);
            var s4 = new ParkScope<EntityRef>();
            bool r1 = Recompute(c4, s4, false);
            bool r2 = Recompute(c4, s4, false);
            c4.CatalogChange();
            bool r3 = Recompute(c4, s4, false);
            check(!r1 && r2 && !r3 && s4.Walks == 2 && s4.Replays == 1, "PSC-4",
                  $"first recompute walks ({!r1}), the next replays ({r2}), a catalog change walks again ({!r3}); walks {s4.Walks}, replays {s4.Replays}");

            // PSC-5: Clear (a load) and Invalidate (a building gone) force a walk; an unfinished walk is never replayed
            s4.Invalidate();
            check(!s4.CanReplay(c4.Order, c4.Catalog), "PSC-5", "Invalidate: the next recompute walks");
            s4.BeginWalk(c4.Order, c4.Catalog);
            check(!s4.CanReplay(c4.Order, c4.Catalog), "PSC-5", "a walk without EndWalk (an exception mid-walk) is never replayed");
            s4.EndWalk();
            s4.Clear();
            check(!s4.CanReplay(c4.Order, c4.Catalog) && s4.Count == 0 && s4.Walks == 0 && s4.Replays == 0, "PSC-5", "Clear (a load): empty, counts reset, walks");
            s4.Add(new EntityRef(9, 1), Role.None);
            check(s4.Count == 0, "PSC-5", "Role.None is not recorded");

            // PSC-6: source pins
            string attr = Regex.Replace(File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiResortAttractivenessSystem.cs")), @"\s+", " ");
            check(attr.Contains("(uint)EntityManager.GetComponentOrderVersion<Game.Buildings.Park>()") &&
                  attr.Contains("m_ParkScope.CanReplay(parkOrder, catalogGeneration) && ScopeAlive()") &&
                  attr.Contains("m_ParkScope.BeginWalk(parkOrder, catalogGeneration); WalkPark(m_ParkScope); m_ParkScope.EndWalk();"), "PSC-6",
                  "CollectAreas keys the replay on Park's order version and the catalog generation, and walks through WalkPark otherwise");
            check(Regex.Matches(attr, @"CompleteDependencyBeforeRO<PrefabRef>\(\)").Count == 1 &&
                  attr.Contains("private void WalkPark(ParkScope<Entity> into) { if (m_ParkQuery.IsEmptyIgnoreFilter) return;"), "PSC-6",
                  "the PrefabRef sync of the park walk lives only in WalkPark (a replay waits for nothing)");
            check(attr.Contains("ParkScopeRules.Classify(m_Ownership.IsGatePrefab(prefab), lodgePrefabs.Contains(prefab), schoolPrefabs.Contains(prefab), patrolPrefabs.Contains(prefab), depotPrefabs.Contains(prefab), owned)"),
                  "PSC-6", "the walk classifies through ParkScopeRules.Classify (the rule PSC-1 pins)");
            check(attr.Contains("m_ParkScope.Clear();"), "PSC-6", "a load clears the scope (the load's first recompute walks)");
        }
    }
}
