// MB-R: the conversion's load rules over saves, at data level. A small model of the entities TrailConvertSystem reads (old run areas,
// trails, husks, glade trees) runs the system's steps with the same pure rules (TrailConvertRules.IsHusk / IsPending / IsStaleTrail /
// IsOrphanSource / RetagIndex, SkiGladeCompose.IsOrphanRun):
//   Load11  RemoveHusks (prefab-less only; trees to the area that holds them), stale trails (trees back, trail deleted), orphan sources
//           (link cleared), converted areas hidden, pending = live run areas without SkiConverted
//   Apply   one step: per pending area its plan's trails (paid shares, m_Source = the area), trees re-tagged, SkiConverted on the area
//   Keep    trails released (m_Link = the first trail of a network), lost runs refunded, areas deleted (their trees go with them)
//   Undo    trails deleted, the signed money difference per area (TrailConvertRules.UndoBooking), trees back on the area, SkiConverted
//           removed
//   DeleteTrail / NarrowTrail  the trail tool's refunds in Review (m_Paid comes back to the city)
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
        public bool Area, Trail, Binding, Converted, Prefab = true, Deleted, TrailEra;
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
                    Link = e.Link, Paid = e.Paid, Class = e.Class, Old = e.Old, TrailEra = e.TrailEra,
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
                bool ours = exists && src.Area && src.Prefab;
                if (TrailConvertRules.IsStaleTrail(set, exists, ours, ours && src.Converted))
                {
                    foreach (SimTree tree in Trees.Where(x => x.Run == t.Id))
                        tree.Run = t.Source;
                    t.Deleted = true;
                    stale++;
                }
                else if (TrailConvertRules.IsOrphanSource(set, exists, ours))
                {
                    t.Source = -1;
                    cleared++;
                }
            }
            Hidden = Ents.Count(e => !e.Deleted && e.Area && e.Converted);
            CollectPending();
        }

        private void CollectPending() =>
            Pending = Ents.Where(e => !e.Deleted && TrailConvertRules.IsPending(e.Area && e.Prefab, e.Converted, false, false, e.TrailEra))
                .Select(e => e.Id).ToList();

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
                Money += TrailConvertRules.UndoBooking(a.Class, a.Paid, paid);
                var ids = new HashSet<int>(trails.Select(t => t.Id));
                foreach (SimTree tree in Trees.Where(x => ids.Contains(x.Run)))
                    tree.Run = a.Id;
                foreach (SimEnt t in trails)
                    t.Deleted = true;
                a.Converted = false;
                a.Class = ConvertClass.None;
            }
            Hidden = 0;
            CollectPending();
        }

        /// <summary>The trail tool's delete: refunds the trail's m_Paid (TrailSystem's delete).</summary>
        public void DeleteTrail(SimEnt t)
        {
            Money += t.Paid;
            t.Deleted = true;
        }

        /// <summary>A narrowing edit: the width difference comes back.</summary>
        public void NarrowTrail(SimEnt t, int refund)
        {
            t.Paid -= refund;
            Money += refund;
        }

        /// <summary>The bulldozer on an area. The guard refuses it on a converted area (TrailConvertRules.RefusesDelete): false.</summary>
        public bool Bulldoze(SimEnt a)
        {
            if (TrailConvertRules.RefusesDelete(a.Converted, true, false))
                return false;
            a.Deleted = true;
            return true;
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
            straight.Deleted = true;   // deleted outside the card (Delete all); the bulldozer is refused, R7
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
            Check(!TrailConvertRules.IsPending(true, false, false, false, true), W + "6", "an area painted under the trail rules is never pending");

            WaitingRunLook();
            RoundTripMoneyTests();
        }

        /// <summary>MB-LOOK: an old run that waits for the conversion choice (frozen) keeps its snow look: the injection runs on it for the
        /// look alone (no measured open state, no made-snow ledger, no upkeep), the score and the bill skip it; a converted (shadowed) area
        /// is never injected. Over the 1.0.5 save: every pending area injects look-only before the apply, none after it. The wiring is a
        /// source scan (the ECS half runs in game: an old save in winter before the choice shows its groomed runs white).</summary>
        private static void WaitingRunLook()
        {
            const string W = "MB-LOOK";
            Check(TrailConvertRules.InjectsSnow(false, true) && TrailConvertRules.LookOnly(false, true), W, "a frozen run injects, look only");
            Check(TrailConvertRules.InjectsSnow(false, false) && !TrailConvertRules.LookOnly(false, false), W, "a run in service injects in full");
            Check(!TrailConvertRules.InjectsSnow(true, false) && !TrailConvertRules.LookOnly(true, false) && !TrailConvertRules.InjectsSnow(true, true),
                  W, "a converted area is never injected (its trails snow themselves)");
            SimSave s = NewSave();
            s.Load11(out _, out _, out _);
            int lookOnly = s.Pending.Count(id => TrailConvertRules.LookOnly(s.Get(id).Converted, true));
            Check(s.Pending.Count == 4 && lookOnly == 4, W, $"a 1.0.5 save waiting for the choice: {lookOnly} of {s.Pending.Count} old runs keep their look");
            s.Prepare();
            s.Apply();
            int injected = s.Ents.Count(e => !e.Deleted && e.Area && TrailConvertRules.InjectsSnow(e.Converted, false));
            Check(injected == 0, W, $"after the apply no hidden area is injected ({injected})");

            string dir = System.IO.Path.Combine(s_Root, "mod", "SkiResortMod", "Systems");
            string inj = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "SkiSnowInjectionSystem.cs"));
            Check(inj.Contains("if (!TrailConvertRules.InjectsSnow(shadowed, frozen))") && inj.Contains("bool lookOnly = TrailConvertRules.LookOnly(shadowed, frozen);") &&
                  !inj.Contains("m_Trails.IsOutOfService(entities[i])"), W, "the injection reads InjectsSnow / LookOnly, not IsOutOfService");
            Check(inj.Contains("if (!lookOnly)\n                    m_RunSnowInputs.Add(") || inj.Contains("if (!lookOnly)\r\n                    m_RunSnowInputs.Add("),
                  W, "a look-only run gets no measured open state");
            Check(inj.Contains("if (!lookOnly)\n                    m_LedgerRuns.Add(") || inj.Contains("if (!lookOnly)\r\n                    m_LedgerRuns.Add("),
                  W, "a look-only run books no made-snow ledger");
            Check(inj.Contains("m_Trails.IsFrozenArea(run))\n                return default;") || inj.Contains("m_Trails.IsFrozenArea(run))\r\n                return default;"),
                  W, "PisteUpkeep reads 0 for a frozen run (the hub's cost rows and the bill)");
            string upkeep = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "SkiRunUpkeepSystem.cs"));
            string score = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "SkiResortAttractivenessSystem.cs"));
            Check(upkeep.Contains("if (IsFrozen(row.Entity))") && score.Contains("if (m_Trails.IsOutOfService(entities[i]))"), W,
                  "the bill and the score still skip a frozen run");
        }

        /// <summary>MB-R7..R9: the money of Review edits and Undo; the bulldozer guard; the trail-era mark; the stale rule's source check.</summary>
        private static void RoundTripMoneyTests()
        {
            const string W = "MB-R";
            // R7: convert, delete the corridor's trail (refunded), Undo: the refund is charged back. Three loops: money and the area's fee
            // never move (the review's farm loop).
            SimSave s = NewSave();
            s.Load11(out _, out _, out _);
            long m0 = s.Money;
            SimEnt corridor = null;
            for (int loop = 0; loop < 3; loop++)
            {
                s.Prepare();
                s.Apply();
                corridor = s.Ents.First(e => !e.Deleted && e.Area && e.Class == ConvertClass.Corridor);
                foreach (SimEnt t in s.Ents.Where(e => !e.Deleted && e.Trail && e.Source == corridor.Id).ToList())
                    s.DeleteTrail(t);
                Check(s.Money - m0 == 1200, W + "7", $"loop {loop}: the trail delete refunds 1200 ({s.Money - m0})");
                s.Undo();
                Check(s.Money == m0, W + "7", $"loop {loop}: Undo charges the refund back (money {s.Money - m0:+0;-0;0})");
                Check(corridor.Paid == 1200 && s.Pending.Count == 4, W + "7", $"loop {loop}: the area keeps its 1200 fee and is pending again");
            }
            Check(TrailConvertRules.UndoBooking(ConvertClass.Corridor, 1200, 0) == -1200, W + "7", "an area with no trail left books -old");

            // R7b: narrow a trail, delete one arm of the network, widen another; Undo settles all of it
            SimSave n = NewSave();
            n.Load11(out _, out _, out _);
            n.Prepare();
            n.Apply();
            long n0 = n.Money;
            SimEnt net = n.Ents.First(e => !e.Deleted && e.Area && e.Class == ConvertClass.Network);
            List<SimEnt> arms = n.Ents.Where(e => !e.Deleted && e.Trail && e.Source == net.Id).OrderBy(e => e.Id).ToList();
            n.NarrowTrail(arms[0], 300);
            n.DeleteTrail(arms[arms.Count - 1]);
            SimEnt bowlTrail = n.Ents.First(e => !e.Deleted && e.Trail && n.Get(e.Source)?.Class == ConvertClass.Corridor);
            bowlTrail.Paid += 500;   // a widening, paid
            n.Money -= 500;
            n.Undo();
            Check(n.Money == n0, W + "7", $"narrow, arm delete and widen, then Undo: money back to the apply state ({n.Money - n0:+0;-0;0})");
            Check(TrailConvertRules.UndoBooking(ConvertClass.Lost, 450, 0) == 0, W + "7", "a lost run books nothing at Undo (it keeps its fee)");
            Check(TrailConvertRules.UndoBooking(ConvertClass.Corridor, -5, 100) == 100, W + "7", "a negative old fee reads as 0");

            // R8: the bulldozer guard. A converted area stays; Undo brings every area back
            SimSave g = NewSave();
            g.Load11(out _, out _, out _);
            g.Prepare();
            g.Apply();
            int refused = g.Ents.Where(e => !e.Deleted && e.Area).ToList().Count(a => !g.Bulldoze(a));
            Check(refused == 4 && g.Ents.Count(e => !e.Deleted && e.Area) == 4, W + "8", $"the bulldozer is refused on all {refused} converted areas");
            g.Undo();
            Check(g.Pending.Count == 4, W + "8", "Undo after the refused bulldozer brings all four runs back");
            Check(TrailConvertRules.RefusesDelete(true, true, false) && !TrailConvertRules.RefusesDelete(true, true, true) &&
                  !TrailConvertRules.RefusesDelete(false, true, false) && !TrailConvertRules.RefusesDelete(true, false, false), W + "8",
                "refused = a delete (not a replace) of a converted area");

            // R9: an area painted in 1.1 (the trail-era stamp bit) is never offered, also not after Undo; the stale rule needs our run area
            SimSave e9 = NewSave();
            var painted = new SimEnt { Id = e9.NextId++, Area = true, Binding = true, Paid = 900, Old = e9.Ents[2].Old, TrailEra = true };
            e9.Ents.Add(painted);
            e9.Load11(out _, out _, out _);
            Check(e9.Pending.Count == 4 && !e9.Pending.Contains(painted.Id), W + "9", "a 1.1-painted area is not pending at load");
            e9.Prepare();
            e9.Apply();
            e9.Undo();
            Check(!e9.Pending.Contains(painted.Id) && !painted.Converted, W + "9", "nor after Undo; it never freezes");
            SimSave st = NewSave();
            st.Load11(out _, out _, out _);
            st.Prepare();
            st.Apply();
            SimEnt anyTrail = st.Ents.First(e => !e.Deleted && e.Trail);
            var notRun = new SimEnt { Id = st.NextId++, Prefab = true };   // a live entity that is not a run area (a building, a prop)
            st.Ents.Add(notRun);
            anyTrail.Source = notRun.Id;
            SimSave st2 = st.Copy();
            st2.Load11(out _, out int stale, out int cleared);
            SimEnt kept = st2.Get(anyTrail.Id);
            Check(stale == 0 && cleared == 1 && kept != null && kept.Source < 0, W + "9",
                $"a source that is not a run area is an orphan link (cleared {cleared}, deleted {stale})");
            Check(!TrailConvertRules.IsStaleTrail(true, true, false, false) && TrailConvertRules.IsOrphanSource(true, true, false) &&
                  TrailConvertRules.IsStaleTrail(true, true, true, false) && !TrailConvertRules.IsOrphanSource(true, true, true), W + "9",
                "stale only for our run area; anything else is an orphan");

            FixRoundRules();
        }

        /// <summary>MB-X: the plan's staleness check, the backup name, the pin clear, the trail-era stamp.</summary>
        private static void FixRoundRules()
        {
            const string W = "MB-X";
            OldRun a = Old(Syn("straight-35"), 1200, 2);
            OldRun Clone(OldRun o) => new OldRun
            {
                Id = o.Id, Ring = (float2[])o.Ring.Clone(), Kind = o.Kind, Features = o.Features, HasBinding = o.HasBinding,
                BindingFlags = o.BindingFlags, PaidAmount = o.PaidAmount, Band = o.Band, PackDepthMm = o.PackDepthMm, PackOpen = o.PackOpen,
            };
            Check(TrailConvertRules.SameInput(a, Clone(a)), W + "1", "the same run reads the same");
            OldRun moved = Clone(a);
            moved.Ring[3] += new float2(0.5f, 0f);
            Check(!TrailConvertRules.SameInput(a, moved), W + "1", "a moved node re-plans");
            OldRun paid = Clone(a);
            paid.PaidAmount += 3000;   // snowmaking bought while the card was closed
            Check(!TrailConvertRules.SameInput(a, paid), W + "1", "a fee paid since the preview re-plans");
            OldRun feat = Clone(a);
            feat.Features = RunFeatures.FromKind((int)RunKind.Night, true, false);
            Check(!TrailConvertRules.SameInput(a, feat), W + "1", "a feature toggled since the preview re-plans");
            OldRun band = Clone(a);
            band.Band = 3;
            Check(!TrailConvertRules.SameInput(a, band), W + "1", "a new band re-plans");
            OldRun pack = Clone(a);
            pack.PackDepthMm = 420;
            pack.PackOpen = true;
            Check(TrailConvertRules.SameInput(a, pack), W + "1", "the snow pack does not re-plan (Apply reads it fresh)");
            Check(!TrailConvertRules.SameInput(a, null) && !TrailConvertRules.SameInput(null, a), W + "1", "a missing read re-plans");
            ConvertPlan p0 = TrailConvertRules.Plan(a, null);
            ConvertPlan p1 = TrailConvertRules.Plan(paid, null);
            Check(PaidOf(p1) == 4200 && PaidOf(p0) == 1200, W + "1", $"the re-plan carries the fee paid since ({PaidOf(p1)}, was {PaidOf(p0)})");

            char[] bad = System.IO.Path.GetInvalidFileNameChars();
            string n1 = TrailConvertRules.BackupNameOf("Mt. A/B: C*D?\\E|\"F\"<G>", "2026-12-04 09-41");
            Check(n1.IndexOfAny(bad) < 0 && n1.EndsWith(" before trails 2026-12-04 09-41"), W + "2", $"no character a file name cannot hold: '{n1}'");
            Check(TrailConvertRules.BackupNameOf("  ... ", "s") == "City before trails s" && TrailConvertRules.BackupNameOf(null, "s") == "City before trails s",
                W + "2", "an empty name reads City");
            Check(TrailConvertRules.BackupNameOf(new string('x', 200), "s").Length == 60 + " before trails s".Length, W + "2", "at most 60 characters of the city");
            Check(TrailConvertRules.BackupNameOf("Mount Saint Bernadette", "s") == "Mount Saint Bernadette before trails s", W + "2", "a plain name stays");

            int f = TrailRules.FlagBandPinned | 1;
            byte r = 2;
            TrailEditRules.ClearPin(ref f, ref r);
            Check((f & TrailRules.FlagBandPinned) == 0 && (f & 1) == 1 && r == 0, W + "3", "a geometry edit clears the pin bit and m_Rating with it");
            int g = 0;
            byte over = 3;   // a future player override (no pin bit): an edit keeps it
            TrailEditRules.ClearPin(ref g, ref over);
            Check(g == 0 && over == 3, W + "3", "without the pin bit, m_Rating stays (the 1.2 override slot)");

            Check(SkiRulesLevel.NewFlags(SkiRulesKind.Run) == SkiRulesLevel.FlagTrailEra && SkiRulesLevel.NewFlags(SkiRulesKind.CatTrack) == SkiRulesLevel.FlagTrailEra,
                W + "4", "runs and cat tracks built now carry the trail-era bit");
            Check(SkiRulesLevel.NewFlags(SkiRulesKind.Station) == 0 && SkiRulesLevel.NewFlags(SkiRulesKind.LiftEdge) == 0, W + "4", "other kinds do not");
            Check((SkiRulesLevel.FlagTrailEra & (SkiRulesLevel.FlagKept | SkiRulesLevel.FlagHandEdited)) == 0, W + "4", "the bit is a free one");

            // X5: the refusal notice is debounced: it shows for a few seconds after the last refused click; a run of clicks opens the hub once
            Check(!TrailConvertRules.RefusalShown(100f, -1f), W + "5", "no refusal yet: no notice");
            Check(TrailConvertRules.RefusalShown(100f, 99f) && !TrailConvertRules.RefusalShown(100f + TrailConvertRules.RefusalNoticeS, 100f), W + "5",
                "the notice shows for RefusalNoticeS after the last refusal");
            float lastOpen = -1f;
            int opens = 0;
            for (float t = 10f; t < 30f; t += 0.5f)   // a click every half second for 20 s
                if (TrailConvertRules.RefusalOpensHub(t, lastOpen)) { lastOpen = t; opens++; }
            Check(opens == 1, W + "5", $"20 s of clicks open the hub once ({opens})");
            Check(TrailConvertRules.RefusalOpensHub(lastOpen + TrailConvertRules.RefusalOpenGapS, lastOpen), W + "5", "after the gap a click opens it again");
        }
    }
}
