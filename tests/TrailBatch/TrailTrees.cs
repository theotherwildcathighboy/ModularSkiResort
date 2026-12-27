// r17 (test slot 11 "trees stand inside the trails"): the trees a trail fells, TrailTreeRules (pure) and the tool paths that call it.
// - TB-TF1 create: a 1 m grid of wild trees around a straight trail and a bent one; every trunk inside the ring falls, none outside;
//          the count matches the plan area; a glade or tree-line member never falls, a filler tree with no run falls like a wild tree
// - TB-TF2 edit: a widen fells only in the swath the trail gained (none inside the old ring); a sideways move fells only on the new
//          ground; a glade trail's edit fells nothing (EditFells)
// - TB-TF3 glades keep their trees: a trail drawn across another live glade trail fells nothing inside that glade's ring and all the
//          rest of its own ring
// - TB-TF6 crowns: a crown more than CrownOverhangM over the skied width falls; members, old ground and glades keep theirs
// - TB-TF4 the tool paths (source scan): the stroke tool and skiResortDev.trail create and edit through TrailSystem (no fellTrees:
//          false), TrailSystem fells on Op.Create and on Edit (the old ring, a glade trail skipped), the planner's build calls the same
//          FellTreesIn (no felling of its own), the cat track tool opts out (its grade cleared the top), the ECS half keeps the planner's
//          filter and the bulldozer's end state. On fca365ad this FAILS: the stroke and dev paths never felled.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void TrailTreeTests()
        {
            TfCreate();
            TfEdit();
            TfGlades();
            TfPaths();
            TfCrowns();
        }

        // TB-TF6: a crown over the skied width falls; branch tips over the edge, members, old ground and glades stay
        private static void TfCrowns()
        {
            TrailShape s = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 30f);   // walls at x = -15 and +15
            float2[] ring = RunSourceRules.TrailRing(s);
            float2 near = new float2(17f, 200f), far = new float2(18.5f, 200f), inside = new float2(5f, 200f);
            // a 4 m crown reaches 3 m past the 1 m overhang: a trunk 2 m off the wall falls, one 3.5 m off stays
            Check(TrailTreeRules.Fells(near, 4f, TrailTreeRules.Tag.None, ring, null, null) &&
                  !TrailTreeRules.Fells(far, 4f, TrailTreeRules.Tag.None, ring, null, null) &&
                  TrailTreeRules.Fells(inside, 0f, TrailTreeRules.Tag.None, ring, null, null), "TB-TF6a",
                "a 4 m crown 2 m off the wall hangs 2 m over the run and falls; 3.5 m off it hangs 0.5 m over (branch tips) and stands; a trunk inside falls");
            Check(!TrailTreeRules.Fells(near, TrailTreeRules.CrownOverhangM, TrailTreeRules.Tag.None, ring, null, null) &&
                  !TrailTreeRules.Fells(near, float.NaN, TrailTreeRules.Tag.None, ring, null, null) &&
                  TrailTreeRules.Fells(near, 0f, TrailTreeRules.Tag.None, ring, null, null) == TrailTreeRules.Fells(near, TrailTreeRules.Tag.None, ring, null, null),
                "TB-TF6b", "a crown no wider than the overhang, or unknown (NaN), keeps the trunk rule; the trunk-only overload is crown 0");
            Check(!TrailTreeRules.Fells(near, 4f, TrailTreeRules.Tag.Member, ring, null, null) &&
                  TrailTreeRules.Fells(near, 4f, TrailTreeRules.Tag.Filler, ring, null, null), "TB-TF6c",
                "a glade or tree-line member stays whatever its crown; a run-less filler tree falls like a wild one");
            // an edit: a crown that already hung over the old ring stands; a widen fells a crown on its new edge
            TrailShape wider = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 34f);   // walls at +-17
            float2[] wring = RunSourceRules.TrailRing(wider);
            float2 edge = new float2(19.5f, 200f);   // 4.5 m off the old wall (stood), 2.5 m off the new one
            Check(!TrailTreeRules.Fells(near, 4f, TrailTreeRules.Tag.None, wring, ring, null) &&
                  TrailTreeRules.Fells(edge, 4f, TrailTreeRules.Tag.None, wring, ring, null), "TB-TF6d",
                "an edit keeps a tree whose crown already hung over the trail and fells a crown over the new ground only");
            // a trunk inside another live glade trail stands, crown or not
            float2[] glade = RunSourceRules.TrailRing(TrailRules.Line(new float2(30f, 0f), new float2(30f, 400f), 26f));   // x 17..43
            Check(!TrailTreeRules.Fells(new float2(18f, 200f), 4f, TrailTreeRules.Tag.None, ring, null, new List<float2[]> { glade }), "TB-TF6e",
                "a tree standing in another glade trail keeps its crown over the new trail (the glade keeps its trees)");
            Check(TrailTreeRules.MaxCrownM == LiftTreeCorridor.MaxCrownM && TrailTreeRules.CrownReachM(100f) == LiftTreeCorridor.MaxCrownM - TrailTreeRules.CrownOverhangM,
                "TB-TF6f", "the crown cap is the lift corridor's (MaxCrownM)");
            // the whole grid: a 4 m crown widens the cut by 3 m a side, not more
            int felled = 0, beyond = 0;
            for (float x = -30f; x <= 30f; x += 0.5f)
            {
                var t = new float2(x + 0.13f, 200.37f);
                if (TrailTreeRules.Fells(t, 4f, TrailTreeRules.Tag.None, ring, null, null))
                {
                    felled++;
                    if (math.abs(t.x) > 15f + 3f)
                        beyond++;
                }
            }
            Check(beyond == 0 && felled == 72, "TB-TF6g", $"across the trail a 4 m crown fells {felled} of 121 trunks (30 m + 3 m a side at 0.5 m), none beyond the reach ({beyond})");
        }

        // the oracle: distance from p to the polyline (not the rule's polygon test)
        private static float TfDist(float2[] pos, float2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < pos.Length; i++)
            {
                float2 a = pos[i], ab = pos[i + 1] - a;
                float t = math.saturate(math.dot(p - a, ab) / math.max(1e-6f, math.dot(ab, ab)));
                best = math.min(best, math.distance(p, a + t * ab));
            }
            return best;
        }

        private static TrailShape TfBent(float widthM)
        {
            // 0..200 north, then 200 m bending 30 degrees east (points every 10 m)
            var pts = new List<float2>();
            for (int k = 0; k <= 20; k++)
                pts.Add(new float2(0f, k * 10f));
            float2 d = new float2(math.sin(math.radians(30f)), math.cos(math.radians(30f)));
            for (int k = 1; k <= 20; k++)
                pts.Add(new float2(0f, 200f) + d * (k * 10f));
            var s = new TrailShape(pts.Count);
            for (int k = 0; k < pts.Count; k++)
            {
                s.Pos[k] = pts[k];
                s.Width[k] = widthM;
                s.Flags[k] = k == 0 || k == pts.Count - 1 ? TrailRules.PointControl : 0;
            }
            return s;
        }

        private static void TfGrid(TrailShape s, float2[] before, IReadOnlyList<float2[]> glades, Func<float2, bool> expect, float lo, float hi,
            out int felled, out int wrong)
        {
            float2[] ring = RunSourceRules.TrailRing(s);
            felled = wrong = 0;
            for (float x = lo; x <= hi; x += 1f)
                for (float y = -40f; y <= 440f; y += 1f)
                {
                    var t = new float2(x + 0.37f, y + 0.61f);   // off the grid lines
                    bool falls = TrailTreeRules.Fells(t, TrailTreeRules.Tag.None, ring, before, glades);
                    if (falls)
                        felled++;
                    int e = expect(t) ? 1 : 0;
                    if (e >= 0 && (falls ? 1 : 0) != e)
                        wrong++;
                }
        }

        private static void TfCreate()
        {
            TrailShape line = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 30f);
            // the oracle skips a 0.2 m band around the wall (float noise) and the end caps (the ring's ends are square)
            TfGrid(line, null, null, t => TfDist(line.Pos, t) < 15f && t.y > 0f && t.y < 400f, -40f, 40f, out int felled, out int wrong);
            int wrongCore = 0;
            float2[] ring = RunSourceRules.TrailRing(line);
            for (float x = -40f; x <= 40f; x += 1f)
                for (float y = -40f; y <= 440f; y += 1f)
                {
                    var t = new float2(x + 0.37f, y + 0.61f);
                    float dd = math.abs(t.x);
                    bool sure = dd < 14.8f && t.y > 0.2f && t.y < 399.8f, out1 = dd > 15.2f || t.y < -0.2f || t.y > 400.2f;
                    bool falls = TrailTreeRules.Fells(t, TrailTreeRules.Tag.None, ring, null, null);
                    if ((sure && !falls) || (out1 && falls))
                        wrongCore++;
                }
            Check(wrongCore == 0, "TB-TF1a", $"{wrongCore} wild tree(s) on a 1 m grid fell outside a straight 30 m trail or stood inside it");
            Check(Math.Abs(felled - 30 * 400) <= 30 * 400 * 0.01, "TB-TF1b", $"{felled} trees felled on a 1 m grid in a 30 x 400 m trail (want 12000 +- 1 %)");
            TrailShape bent = TfBent(24f);
            float2[] bring = RunSourceRules.TrailRing(bent);
            int bad = 0, fb = 0;
            for (float x = -40f; x <= 140f; x += 1f)
                for (float y = -40f; y <= 440f; y += 1f)
                {
                    var t = new float2(x + 0.37f, y + 0.61f);
                    float dd = TfDist(bent.Pos, t);
                    bool falls = TrailTreeRules.Fells(t, TrailTreeRules.Tag.None, bring, null, null);
                    if (falls)
                        fb++;
                    bool endZone = t.y < 0.5f || math.distance(t, bent.Pos[bent.Count - 1]) < 13f;
                    if (!endZone && ((dd < 11.8f && !falls) || (dd > 12.6f && falls)))   // the miter at the bend reaches a little past w/2
                        bad++;
                }
            Check(bad == 0 && Math.Abs(fb - 24f * 400f) <= 24f * 400f * 0.02f, "TB-TF1c",
                $"bent trail: {bad} tree(s) on the wrong side of the wall, {fb} felled (want 9600 +- 2 %)");
            var mid = new float2(0.3f, 100.3f);
            Check(!TrailTreeRules.Fells(mid, TrailTreeRules.Tag.Member, ring, null, null) &&
                  TrailTreeRules.Fells(mid, TrailTreeRules.Tag.Filler, ring, null, null) &&
                  TrailTreeRules.TagOf(false, false, true) == TrailTreeRules.Tag.None &&
                  TrailTreeRules.TagOf(true, true, true) == TrailTreeRules.Tag.Filler &&
                  TrailTreeRules.TagOf(true, true, false) == TrailTreeRules.Tag.Member &&
                  TrailTreeRules.TagOf(true, false, false) == TrailTreeRules.Tag.Member &&
                  TrailTreeRules.TagOf(true, false, true) == TrailTreeRules.Tag.Member, "TB-TF1d",
                "a glade / tree-line member stays, a filler tree with no run falls (the planner's T150 tags)");
            Check(!TrailTreeRules.Fells(mid, TrailTreeRules.Tag.None, null, null, null) &&
                  !TrailTreeRules.Fells(mid, TrailTreeRules.Tag.None, new[] { new float2(0f, 0f), new float2(1f, 1f) }, null, null),
                "TB-TF1e", "no ring (or a degenerate one) fells nothing");
        }

        private static void TfEdit()
        {
            TrailShape before = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 30f);
            TrailShape wide = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 40f);
            float2[] oldRing = RunSourceRules.TrailRing(before), newRing = RunSourceRules.TrailRing(wide);
            int felled = 0, inOld = 0;
            for (float x = -40f; x <= 40f; x += 1f)
                for (float y = -40f; y <= 440f; y += 1f)
                {
                    var t = new float2(x + 0.37f, y + 0.61f);
                    if (!TrailTreeRules.Fells(t, TrailTreeRules.Tag.None, newRing, oldRing, null))
                        continue;
                    felled++;
                    if (TrailTreeRules.Inside(oldRing, t))
                        inOld++;
                }
            Check(inOld == 0 && Math.Abs(felled - 2 * 5 * 400) <= 2 * 5 * 400 * 0.02, "TB-TF2a",
                $"widen 30 -> 40 m: {felled} felled (want the two 5 m swaths, 4000 +- 2 %), {inOld} inside the old ring");
            TrailShape moved = TrailRules.Line(new float2(10f, 0f), new float2(10f, 400f), 30f);
            float2[] movedRing = RunSourceRules.TrailRing(moved);
            int fm = 0, badM = 0;
            for (float x = -40f; x <= 40f; x += 1f)
                for (float y = -40f; y <= 440f; y += 1f)
                {
                    var t = new float2(x + 0.37f, y + 0.61f);
                    if (!TrailTreeRules.Fells(t, TrailTreeRules.Tag.None, movedRing, oldRing, null))
                        continue;
                    fm++;
                    if (t.x < 15f || t.x > 25f)
                        badM++;
                }
            Check(badM == 0 && Math.Abs(fm - 10 * 400) <= 10 * 400 * 0.02, "TB-TF2b",
                $"move 10 m east: {fm} felled (want the 10 m strip gained, 4000 +- 2 %), {badM} outside it");
            Check(TrailTreeRules.EditFells(false) && !TrailTreeRules.EditFells(true), "TB-TF2c", "an edit fells unless the trail is a glade trail");
        }

        private static void TfGlades()
        {
            TrailShape run = TrailRules.Line(new float2(0f, 0f), new float2(0f, 400f), 30f);
            TrailShape glade = TrailRules.Line(new float2(-100f, 200f), new float2(100f, 200f), 40f);   // crosses at y 180..220
            float2[] ring = RunSourceRules.TrailRing(run), gRing = RunSourceRules.TrailRing(glade);
            var glades = new List<float2[]> { gRing };
            int inGlade = 0, felled = 0;
            for (float x = -40f; x <= 40f; x += 1f)
                for (float y = -40f; y <= 440f; y += 1f)
                {
                    var t = new float2(x + 0.37f, y + 0.61f);
                    if (!TrailTreeRules.Fells(t, TrailTreeRules.Tag.None, ring, null, glades))
                        continue;
                    felled++;
                    if (TrailTreeRules.Inside(gRing, t))
                        inGlade++;
                }
            Check(inGlade == 0 && Math.Abs(felled - 30 * (400 - 40)) <= 30 * 360 * 0.01, "TB-TF3",
                $"a trail across a glade trail: {inGlade} felled inside the glade, {felled} elsewhere (want 10800 +- 1 %)");
        }

        private static void TfPaths()
        {
            string Src(string rel)
            {
                string p = FindUp(rel);
                return p == null ? "" : File.ReadAllText(p).Replace("\r\n", "\n");
            }
            string stroke = Src("mod/SkiResortMod/Systems/TrailStrokeToolSystem.cs"), dev = Src("mod/SkiResortMod/Systems/TrailDevUISystem.cs");
            string pending = Src("mod/SkiResortMod/Systems/TrailStrokeToolSystem.Pending.cs");   // a stroke is created from the pending trail
            string sys = Src("mod/SkiResortMod/Systems/TrailSystem.cs"), edit = Src("mod/SkiResortMod/Systems/TrailSystem.Edit.cs");
            string trees = Src("mod/SkiResortMod/Systems/TrailSystem.Trees.cs"), planner = Src("mod/SkiResortMod/Systems/QuickRunsToolSystem.Trails.cs");
            string cat = Src("mod/SkiResortMod/Systems/TrailSystem.TrackEarth.cs");
            Check(pending.Contains("m_Trails.RequestCreate(m_Pending[i], Kind, PieceFlags(i), $\"pending trail") && stroke.Contains("BeginPending(shape, joinStart, joinEnd, src);") &&
                  stroke.Contains("m_Trails.RequestEdit(trail, preview, what, \"handle\");") && !stroke.Contains("fellTrees: false") &&
                  !pending.Contains("fellTrees: false"), "TB-TF4a", "the stroke tool creates and edits through TrailSystem with the default (felling) create");
            Check(dev.Contains("m_Trails.RequestCreate(TrailRules.Line(") && dev.Contains("m_Trails.RequestEdit(e, n, \"width\", \"dev\");") &&
                  !dev.Contains("fellTrees: false"), "TB-TF4b", "skiResortDev.trail creates and edits through TrailSystem with the default (felling) create");
            Check(!sys.Contains("fellTrees") && !sys.Contains("r.Fell") &&
                  sys.Contains("if (made != Entity.Null)\n                        FellTreesIn(made, r.Shape, null, "), "TB-TF4c",
                "TrailSystem fells inside every created trail (one tree rule, r247: no opt-out)");
            Check(edit.Contains("if (TrailTreeRules.EditFells(IsGladeTrail(e)))\n                FellTreesIn(e, shape, RunSourceRules.TrailRing(ShapeOf(snap.Points)), "),
                "TB-TF4d", "a handle edit fells on the new ground only (the old ring), never on a glade trail");
            Check(planner.Contains("felled += trails.FellTreesIn(o.Trail, m_PlanShapes[i], null, \"planner build\", fell);") &&
                  !planner.Contains("RunAreaEmit.DeleteLikeBulldozer") && !planner.Contains("private int FellTreesIn("), "TB-TF4e",
                "the planner's build fells through the same TrailSystem.FellTreesIn (no felling of its own)");
            Check(cat.Contains("FellTreesIn(made, t.Shape, null, \"cat track \" + source, step);") && !cat.Contains("ClearTrees"), "TB-TF4f",
                "a graded cat track fells through the trail's FellTreesIn (r247: one tree rule, no ClearTrees of its own)");
            Check(trees.Contains("if (!rock && (!trees || !EntityManager.HasComponent<Game.Objects.Tree>(e)))") &&
                  trees.Contains("EntityManager.HasComponent<Owner>(e) || EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Temp>(e)") &&
                  trees.Contains("TrailTreeRules.Fells(tr.m_Position.xz, crown, tag, ring, before, glades)") && trees.Contains("float crown = CrownOf(e);") &&
                  trees.Contains("RunAreaEmit.DeleteLikeBulldozer(EntityManager, e);") && trees.Contains("m_Layer == SkiRunTreeMember.LayerFiller"),
                "TB-TF4g", "the ECS half keeps the planner's filter (Tree, no Owner, not Deleted / Temp), the rule and the bulldozer's end state");
            // TB-TF7: rocks of the map
            Check(TrailRules.ClearsRocks(TrailRules.TrailGroomed) && TrailRules.ClearsRocks(TrailRules.TrailCatTrack) && !TrailRules.ClearsRocks(TrailRules.TrailNatural) &&
                  !TrailRules.ClearsRocks(TrailRules.TrailBowl), "TB-TF7a", "rocks go where the snowcat works; a natural trail and a bowl keep them");
            Check(trees.Contains("EntityManager.HasComponent<Native>(e)") && trees.Contains("Game.Objects.GeometryFlags.Overridable") &&
                  trees.Contains("bool rock = rocks && IsMapRock(e);") && trees.Contains("m_AnyObject = rocks") && trees.Contains("AddComponent<Native>(e)"), "TB-TF7b",
                "only the map's own rocks that the game too would clear for a road, and an undo makes them the map's again");
        }
    }
}
