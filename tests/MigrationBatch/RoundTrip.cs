// MB-R: the conversion's load rules over saves, at data level. A small model of the entities TrailConvertSystem reads (old run areas,
// trails, husks, glade trees) runs the system's steps with the same pure rules (TrailConvertRules.IsHusk / IsPending / IsStaleTrail /
// IsOrphanSource / RetagIndex, SkiGladeCompose.IsOrphanRun):
//   Load11  RemoveHusks (prefab-less only; trees to the area that holds them), stale trails (trees back, trail deleted), orphan sources
//           (link cleared), converted areas hidden, pending = live run areas without SkiConverted
//   Apply   one step: per pending area its plan's trails (paid shares, m_Source = the area), trees re-tagged, SkiConverted on the area
//   Keep    trails released (m_Link = the first trail of a network), lost runs refunded, areas deleted (their trees go with them)
//   Undo    trails deleted, edit money back, trees back on the area, SkiConverted removed
//   Load10x a build without the 1.1 types: SkiTrail, its buffers and SkiConverted are dropped (the binding stays: a husk); the glade
//           cleanup's orphan rule of that build runs (1.0.6: IsOrphanRun, binding = live; 1.0.5: no Area = orphan)
// The ECS half (queries, Hidden, the backup save, the hub) is the in-game sheet's (T5-REPORT G-M).

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using TrailSpikes;
using Unity.Mathematics;

namespace MigrationBatch
{
    internal sealed class SimEnt
    {
        public int Id;
        public bool Area, Trail, Binding, Converted, Prefab = true, Deleted;
        public int Source = -1, Link = -1, Paid;
        public ConvertClass Class;
        public OldRun Old;
    }

    internal sealed class SimTree
    {
        public int Run;
        public float2 Pos;
    }

    internal sealed class SimSave
    {
        public List<SimEnt> Ents = new List<SimEnt>();
        public List<SimTree> Trees = new List<SimTree>();
        public long Money;
        public int NextId = 1;
        public readonly Dictionary<int, ConvertPlan> Plans = new Dictionary<int, ConvertPlan>();
        public int Hidden;
        public List<int> Pending = new List<int>();

        public SimEnt Get(int id) => Ents.FirstOrDefault(e => e.Id == id && !e.Deleted);

        public SimSave Copy()
        {
            var c = new SimSave { Money = Money, NextId = NextId };
            foreach (SimEnt e in Ents.Where(x => !x.Deleted))
                c.Ents.Add(new SimEnt
                {
                    Id = e.Id, Area = e.Area, Trail = e.Trail, Binding = e.Binding, Converted = e.Converted, Prefab = e.Prefab, Source = e.Source,
                    Link = e.Link, Paid = e.Paid, Class = e.Class, Old = e.Old,
                });
            foreach (SimTree t in Trees)
                c.Trees.Add(new SimTree { Run = t.Run, Pos = t.Pos });
            return c;
        }

        // ---- 1.1

        public void Load11(out int husks, out int stale, out int cleared)
        {
            Plans.Clear();
            husks = stale = cleared = 0;
            var husk = new HashSet<int>(Ents.Where(e => !e.Deleted && TrailConvertRules.IsHusk(e.Binding, e.Area, e.Trail, false, false) && !e.Prefab)
                .Select(e => e.Id));
            foreach (SimTree t in Trees)
            {
                if (!husk.Contains(t.Run))
                    continue;
                SimEnt area = Ents.FirstOrDefault(a => !a.Deleted && a.Area && ConvertGeo.Inside(t.Pos, a.Old.Ring));
                if (area != null)
                    t.Run = area.Id;
            }
            foreach (SimEnt e in Ents.Where(e => husk.Contains(e.Id)))
                e.Deleted = true;
            husks = husk.Count;
            GladeCleanup(SkiGladeCompose.IsOrphanRun);
            foreach (SimEnt t in Ents.Where(e => !e.Deleted && e.Trail).ToList())
            {
                bool set = t.Source >= 0;
                SimEnt src = set ? Get(t.Source) : null;
                bool exists = src != null;
                if (TrailConvertRules.IsStaleTrail(set, exists, exists && src.Converted))
                {
                    foreach (SimTree tree in Trees.Where(x => x.Run == t.Id))
                        tree.Run = t.Source;
                    t.Deleted = true;
                    stale++;
                }
                else if (TrailConvertRules.IsOrphanSource(set, exists))
                {
                    t.Source = -1;
                    cleared++;
                }
            }
            Hidden = Ents.Count(e => !e.Deleted && e.Area && e.Converted);
            Pending = Ents.Where(e => !e.Deleted && TrailConvertRules.IsPending(e.Area && e.Prefab, e.Converted, false, false)).Select(e => e.Id).ToList();
        }

        public void Prepare()
        {
            foreach (int id in Pending)
            {
                SimEnt a = Get(id);
                Plans[id] = TrailConvertRules.Plan(a.Old, null);
            }
        }

        public int Apply()
        {
            int made = 0;
            foreach (int id in Pending)
            {
                SimEnt a = Get(id);
                if (a == null || a.Converted || !Plans.TryGetValue(id, out ConvertPlan plan))
                    continue;
                var trails = new List<SimEnt>();
                foreach (ConvertTrail ct in plan.Trails)
                {
                    var t = new SimEnt { Id = NextId++, Trail = true, Binding = true, Prefab = false, Source = id, Paid = ct.Paid };
                    Ents.Add(t);
                    trails.Add(t);
                }
                foreach (SimTree tree in Trees.Where(x => x.Run == id))
                {
                    int k = TrailConvertRules.RetagIndex(plan, tree.Pos);
                    if (k >= 0 && k < trails.Count)
                        tree.Run = trails[k].Id;
                }
                a.Converted = true;
                a.Class = plan.Class;
                made += trails.Count;
            }
            Hidden = Ents.Count(e => !e.Deleted && e.Area && e.Converted);
            Pending.Clear();
            return made;
        }

        public void Keep()
        {
            foreach (SimEnt a in Ents.Where(e => !e.Deleted && e.Area && e.Converted).ToList())
            {
                List<SimEnt> trails = Ents.Where(t => !t.Deleted && t.Trail && t.Source == a.Id).OrderBy(t => t.Id).ToList();
                int group = trails.Count > 1 ? trails[0].Id : -1;
                foreach (SimEnt t in trails)
                {
                    t.Source = -1;
                    t.Link = group;
                }
                if (a.Class == ConvertClass.Lost && a.Binding && a.Paid > 0)
                    Money += a.Paid;
                a.Deleted = true;
            }
            GladeCleanup(SkiGladeCompose.IsOrphanRun);
            Hidden = 0;
        }

        public void Undo()
        {
            foreach (SimEnt a in Ents.Where(e => !e.Deleted && e.Area && e.Converted).ToList())
            {
                List<SimEnt> trails = Ents.Where(t => !t.Deleted && t.Trail && t.Source == a.Id).ToList();
                int paid = trails.Sum(t => t.Paid);
                Money += Math.Max(0, paid - Math.Max(0, a.Paid));
                var ids = new HashSet<int>(trails.Select(t => t.Id));
                foreach (SimTree tree in Trees.Where(x => ids.Contains(x.Run)))
                    tree.Run = a.Id;
                foreach (SimEnt t in trails)
                    t.Deleted = true;
                a.Converted = false;
                a.Class = ConvertClass.None;
            }
            Hidden = 0;
            Pending = Ents.Where(e => !e.Deleted && TrailConvertRules.IsPending(e.Area && e.Prefab, e.Converted, false, false)).Select(e => e.Id).ToList();
        }

        // ---- an older build

        public void Load10x(Func<bool, bool, bool, bool, bool> orphanRule)
        {
            foreach (SimEnt e in Ents)
            {
                e.Trail = false;       // SkiTrail and its buffers: unknown types, skipped (ComponentSerializer)
                e.Source = e.Link = -1;
                e.Converted = false;   // SkiConverted: unknown, skipped; the area loads as a visible run
            }
            GladeCleanup(orphanRule);
            Hidden = 0;
            Pending.Clear();
            Plans.Clear();
        }

        /// <summary>The glade cleanup: a tree whose run is dead loses its tag (Run = -1; the tree stays).</summary>
        public void GladeCleanup(Func<bool, bool, bool, bool, bool> orphanRule)
        {
            foreach (SimTree t in Trees)
            {
                if (t.Run < 0)
                    continue;
                SimEnt r = Ents.FirstOrDefault(e => e.Id == t.Run);
                bool exists = r != null && !r.Deleted;
                if (orphanRule(false, exists, exists && r.Area, exists && r.Binding))
                    t.Run = -1;
            }
        }

        public static bool OrphanRule105(bool isNull, bool exists, bool hasArea, bool hasBinding) => isNull || !exists || !hasArea;
    }

    internal static partial class Program
    {
        /// <summary>A save with a network (Y), a bowl (blob), a corridor and a small lost run, glade trees in each, money 100,000.</summary>
        private static SimSave NewSave()
        {
            var s = new SimSave { Money = 100000 };
            void AddRun(RunShape shape, int paid)
            {
                OldRun old = Old(shape, paid);
                var a = new SimEnt { Id = s.NextId++, Area = true, Binding = true, Paid = paid, Old = old };
                s.Ents.Add(a);
                float2 lo = shape.Ring[0], hi = shape.Ring[0];
                foreach (float2 q in shape.Ring)
                {
                    lo = math.min(lo, q);
                    hi = math.max(hi, q);
                }
                for (float x = lo.x; x <= hi.x; x += 37f)
                    for (float z = lo.y; z <= hi.y; z += 37f)
                        if (ConvertGeo.Inside(new float2(x, z), shape.Ring))
                            s.Trees.Add(new SimTree { Run = a.Id, Pos = new float2(x, z) });
            }
            AddRun(Syn("y-run-50-40"), 5000);
            AddRun(Syn("blob-500x400"), 3000);
            AddRun(Syn("straight-35"), 1200);
            var ring = new List<float2>();
            for (int i = 0; i < 24; i++)
            {
                double t = 2 * Math.PI * i / 24;
                ring.Add(new float2((float)(-3000 + 26 * Math.Cos(t)), (float)(20 * Math.Sin(t))));
            }
            var small = new RunShape { Id = "small", Kind = "Groomed", Ring = ring.ToArray(), HeightFn = q => 0.0 };
            AddRun(small, 450);
            return s;
        }

        private static int TaggedTrees(SimSave s) => s.Trees.Count(t => t.Run >= 0);

        private static void RoundTripTests()
        {
            const string W = "MB-R";
            // R1: a fresh 1.0.5 save in 1.1; convert; a save mid-review and a reload: nothing converts twice
            SimSave s = NewSave();
            int treesBefore = TaggedTrees(s);
            s.Load11(out int husks, out _, out _);
            Check(husks == 0 && s.Pending.Count == 4 && s.Hidden == 0, W + "1", $"a 1.0.5 save: {s.Pending.Count} pending, {husks} husks");
            s.Prepare();
            long money0 = s.Money;
            int made = s.Apply();
            Check(made >= 4 && s.Money == money0, W + "1", $"apply makes {made} trail(s) and charges nothing (money {s.Money - money0:+0;-0;0})");
            Check(s.Hidden == 4, W + "1", $"all four areas hidden ({s.Hidden})");
            int lostTrees = s.Trees.Count(t => s.Get(t.Run)?.Class == ConvertClass.Lost);
            Check(TaggedTrees(s) == treesBefore && s.Trees.Count(t => s.Get(t.Run)?.Trail == true) == treesBefore - lostTrees, W + "1",
                "every tree of a converted run is on a trail; a lost run's trees stay on its area");
            int trailsAfter = s.Ents.Count(e => !e.Deleted && e.Trail);
            SimSave reload = s.Copy();
            reload.Load11(out husks, out int stale, out int cleared);
            Check(reload.Pending.Count == 0 && reload.Hidden == 4 && husks == 0 && stale == 0 && cleared == 0, W + "1",
                $"a reload mid-review: {reload.Pending.Count} pending, {reload.Hidden} hidden, {stale} stale");
            reload.Prepare();
            Check(reload.Apply() == 0 && reload.Ents.Count(e => !e.Deleted && e.Trail) == trailsAfter, W + "1", "a second migration is a no-op");

            // R2: 1.1 (mid-review) -> 1.0.6 -> 1.1
            SimSave old6 = s.Copy();
            old6.Load10x(SkiGladeCompose.IsOrphanRun);
            int huskCount = old6.Ents.Count(e => e.Binding && !e.Area);
            Check(huskCount == trailsAfter, W + "2", $"1.0.6 keeps {huskCount} husk(s) (binding, no area, no trail) of {trailsAfter} trails");
            Check(TaggedTrees(old6) == treesBefore, W + "2", $"1.0.6 keeps every glade tag ({TaggedTrees(old6)} of {treesBefore}): a husk is a live run there");
            SimSave old5 = s.Copy();
            old5.Load10x(SimSave.OrphanRule105);
            Check(TaggedTrees(old5) < treesBefore, W + "2", $"1.0.5's rule strips the tags on husks ({TaggedTrees(old5)} of {treesBefore} left): why 1.0.5 is no rollback");
            SimSave back = old6.Copy();
            back.Load11(out husks, out stale, out cleared);
            Check(husks == huskCount && back.Ents.Count(e => !e.Deleted && e.Binding && !e.Area) == 0, W + "2", $"1.1 removes the {husks} husk(s)");
            Check(back.Pending.Count == 4 && back.Hidden == 0, W + "2", $"the old runs are pending again ({back.Pending.Count})");
            Check(back.Trees.All(t => t.Run >= 0 && back.Get(t.Run)?.Area == true), W + "2", "every glade tree is back on the old run that holds it");
            back.Prepare();
            Check(back.Apply() == made, W + "2", "the second conversion makes the same trails");

            // R3: 1.1 after Keep trails -> 1.0.6 -> 1.1: the trails do not survive an older build (the changelog's warning)
            SimSave kept = s.Copy();
            long beforeKeep = kept.Money;
            kept.Keep();
            Check(kept.Money - beforeKeep == 450, W + "3", $"Keep trails refunds the lost run's 450 ({kept.Money - beforeKeep})");
            Check(kept.Ents.Count(e => !e.Deleted && e.Area) == 0 && kept.Ents.Where(e => !e.Deleted && e.Trail).All(e => e.Source < 0), W + "3",
                "the areas are gone and the trails are the player's");
            Check(kept.Ents.Where(e => !e.Deleted && e.Trail).GroupBy(e => e.Link).Any(g => g.Key >= 0 && g.Count() >= 2), W + "3",
                "the network's trails share one group link (W22)");
            kept.Load11(out husks, out _, out _);
            Check(husks == 0 && kept.Pending.Count == 0 && kept.Hidden == 0, W + "3", "a reload after Keep has nothing to do");
            SimSave kept6 = kept.Copy();
            kept6.Load10x(SkiGladeCompose.IsOrphanRun);
            kept6.Load11(out husks, out _, out _);
            Check(husks > 0 && kept6.Pending.Count == 0 && kept6.Ents.Count(e => !e.Deleted) == 0, W + "3",
                $"after Keep, a 1.0.6 round trip loses the trails: {husks} husk(s) removed, nothing pending");
            Check(kept6.Trees.All(t => t.Run < 0), W + "3", "their glade trees stay, untagged");

            // R4: interrupted: a save before Convert (offer, or the backup running) reloads to the same plans; Undo after a reload
            SimSave offer = NewSave();
            offer.Load11(out _, out _, out _);
            offer.Prepare();
            SimSave offerReload = offer.Copy();
            offerReload.Load11(out _, out _, out _);
            offerReload.Prepare();
            Check(offerReload.Pending.Count == 4 && offerReload.Plans.Values.Sum(p => p.Trails.Count) == offer.Plans.Values.Sum(p => p.Trails.Count), W + "4",
                "a save before Convert reloads to the same plans");
            SimSave undo = s.Copy();
            undo.Load11(out _, out _, out _);
            SimEnt firstTrail = undo.Ents.First(e => !e.Deleted && e.Trail);
            firstTrail.Paid += 800;   // a width edit after the conversion, paid on top
            undo.Money -= 800;
            long beforeUndo = undo.Money;
            undo.Undo();
            Check(undo.Money - beforeUndo == 800, W + "4", $"Undo books back the edit money only ({undo.Money - beforeUndo})");
            Check(undo.Ents.Count(e => !e.Deleted && e.Trail) == 0 && undo.Pending.Count == 4, W + "4", "Undo: the trails are gone, the runs pending again");
            Check(undo.Trees.All(t => undo.Get(t.Run)?.Area == true) && TaggedTrees(undo) == treesBefore, W + "4", "Undo: every tree back on its run");

            // R5: a stale trail (its area lost SkiConverted) is deleted before the area converts again; an orphan source is cleared
            SimSave st = s.Copy();
            SimEnt area = st.Ents.First(e => e.Area && e.Class == ConvertClass.Network);
            area.Converted = false;
            int trailsOfArea = st.Ents.Count(e => e.Trail && e.Source == area.Id);
            SimEnt straight = st.Ents.First(e => e.Area && e.Class == ConvertClass.Corridor);
            straight.Deleted = true;   // bulldozed while hidden
            st.Load11(out _, out stale, out cleared);
            Check(stale == trailsOfArea && st.Ents.Count(e => !e.Deleted && e.Trail && e.Source == area.Id) == 0, W + "5",
                $"{stale} stale trail(s) deleted (expected {trailsOfArea})");
            Check(st.Pending.SequenceEqual(new[] { area.Id }), W + "5", "the area is pending once, without a second set of trails");
            Check(st.Trees.Where(t => st.Get(t.Run)?.Id == area.Id).Count() > 0, W + "5", "its trees are back on the area");
            Check(cleared == 1, W + "5", $"the bulldozed area's trail keeps living with its link cleared ({cleared})");

            // R6: the husk rule
            Check(TrailConvertRules.IsHusk(true, false, false, false, false), W + "6", "binding, no area, no trail: a husk");
            Check(!TrailConvertRules.IsHusk(true, true, false, false, false), W + "6", "an area run is no husk");
            Check(!TrailConvertRules.IsHusk(true, false, true, false, false), W + "6", "a trail is no husk");
            Check(!TrailConvertRules.IsHusk(true, false, false, true, false) && !TrailConvertRules.IsHusk(true, false, false, false, true), W + "6",
                "deleted or temp: no husk");
            Check(!TrailConvertRules.IsHusk(false, false, false, false, false), W + "6", "no binding: no husk");
            SimSave pref = NewSave();
            pref.Ents.Add(new SimEnt { Id = pref.NextId++, Binding = true, Prefab = true });   // an entity with a prefab: never removed as a husk
            pref.Load11(out husks, out _, out _);
            Check(husks == 0, W + "6", "an entity with a prefab is never removed as a husk");
            Check(!TrailConvertRules.IsPending(true, true, false, false) && TrailConvertRules.IsPending(true, false, false, false) &&
                  !TrailConvertRules.IsPending(false, false, false, false), W + "6", "pending = a live run area without the mark");
        }
    }
}
