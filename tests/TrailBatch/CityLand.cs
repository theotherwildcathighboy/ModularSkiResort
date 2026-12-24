// The city limits (Systems/CityLand.cs): no new trail, bowl or grading on map tiles the city does not own. Cases TB-LA:
// - 1 no unowned tile: nothing is refused. 2 Outside: the tiles, the slack at the border, no gap between two unowned tiles, the map's edge
// - 3 a new trail: inside, across the border, by one wall only, along the border within the slack
// - 4 edits of a trail a save holds outside: more is refused, a wide run-out inside gives a neck outside nothing, 20 edits do not add up
// - 5 the join of two trails counts what both had outside. 6 bowls by their cells
// - 7 the Create button's reason: the shape and highway refusals first, a bought tile, the kept verdicts
// - 8 rings that are no boxes, the lookup grid against a plain scan. 9 the tools ask the rule (source)
// - 10 an end whose join or snap would leave the city keeps its place, the other end still joins or snaps

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static float2[] LaTile(float x0, float z0, float size) => new[]
        {
            new float2(x0, z0), new float2(x0, z0 + size), new float2(x0 + size, z0 + size), new float2(x0 + size, z0),
        };

        private static TrailShape LaTrail(float x0, float z0, float x1, float z1, float width = 30f) =>
            TrailRules.Line(new float2(x0, z0), new float2(x1, z1), width);

        /// <summary>A trail along z = 300: 100 m wide up to x = 300 (its run-out in the city), 10 m from x = 560 on.</summary>
        private static TrailShape LaNeck(float x1)
        {
            TrailShape s = LaTrail(100f, 300f, x1, 300f, 10f);
            for (int i = 0; i < s.Count; i++)
                s.Width[i] = math.lerp(100f, 10f, math.saturate((s.Pos[i].x - 300f) / 260f));
            return s;
        }

        private static CoverageMask LaBowl(float x0, float z0, float x1, float z1, byte v = 255)
        {
            var m = new CoverageMask(CoverageRules.DefaultStepCm);
            for (int j = m.CellOf(z0); j < m.CellOf(z1); j++)
                for (int i = m.CellOf(x0); i < m.CellOf(x1); i++)
                    m.Set(i, j, v);
            return m;
        }

        private static void CityLandTests()
        {
            // the city owns the tile x 0..600, z 0..600; the three tiles east, north and north-east are not bought
            var east = LaTile(600f, 0f, 600f);
            var tiles = new List<float2[]> { east, LaTile(0f, 600f, 600f), LaTile(600f, 600f, 600f) };
            CityLand land = CityLand.Of(tiles);
            const string trail = CityLand.RefuseTrail, bowl = CityLand.RefuseBowl;

            // TB-LA1
            string w = "TB-LA1";
            Check(trail == "REFUSE_LAND" && bowl == "REFUSE_BOWL_LAND", w, "the notice keys");
            Check(CityLand.Of(null) == null && CityLand.Of(new List<float2[]>()) == null && CityLand.Of(new List<float2[]> { null, new float2[2] }) == null, w,
                  "a city that owns every tile has no land object");
            TrailShape far = LaTrail(700f, 300f, 1100f, 300f);
            Check(CityLand.Refusal(null, far) == null && CityLand.JoinRefusal(null, far, far, far) == null && CityLand.BowlRefusal(null, LaBowl(700f, 100f, 900f, 300f), null) == null,
                  w, "no land object, no refusal");
            Check(land != null && land.Count == 3, w, "three tiles");

            // TB-LA2
            w = "TB-LA2";
            Check(!land.Outside(new float2(300f, 300f)) && land.Outside(new float2(900f, 300f)) && land.Outside(new float2(300f, 900f)), w, "owned and unowned tiles");
            Check(!land.Outside(new float2(600f + CityLand.SlackM - 0.5f, 300f)) && land.Outside(new float2(600f + CityLand.SlackM + 0.5f, 300f)), w, "the slack at the border");
            Check(land.Outside(new float2(900f, 599.5f)) && land.Outside(new float2(900f, 600f)) && land.Outside(new float2(900f, 600.5f)), w,
                  "no slack between two unowned tiles");
            Check(!land.Outside(new float2(1300f, 300f)) && !land.Outside(new float2(-50f, 300f)), w, "off every tile: the map edge has its own rules");
            Check(!land.Touches(new float2(10f, 10f), new float2(500f, 500f)) && land.Touches(new float2(10f, 10f), new float2(650f, 500f)), w, "the box reject");

            // TB-LA3
            w = "TB-LA3";
            Check(CityLand.Refusal(land, LaTrail(100f, 300f, 500f, 300f)) == null, w, "a trail inside the city");
            Check(CityLand.Refusal(land, LaTrail(100f, 300f, 900f, 300f)) == trail, w, "a trail across the border");
            Check(CityLand.Refusal(land, far) == trail, w, "a trail outside the city");
            Check(CityLand.Refusal(land, LaTrail(590f, 100f, 590f, 500f)) == trail, w, "the spine inside, one wall 5 m over the border");
            Check(CityLand.Refusal(land, LaTrail(586f, 100f, 586f, 500f)) == null, w, "a trail along the border, its wall 1 m over it");
            Check(land.OutsideM2(LaTrail(100f, 300f, 500f, 300f)) == 0.0 && Math.Abs(land.OutsideM2(far) - 400.0 * 30.0) < 0.1, w, $"the area outside: {land.OutsideM2(far):F1} m2");

            // TB-LA4
            w = "TB-LA4";
            TrailShape old = LaTrail(100f, 300f, 900f, 300f);
            Check(CityLand.Refusal(land, old, old) == null, w, "no change");
            Check(CityLand.Refusal(land, LaTrail(100f, 300f, 800f, 300f), old) == null, w, "shorter outside");
            Check(CityLand.Refusal(land, LaTrail(100f, 340f, 900f, 340f), old) == null, w, "moved along the border");
            Check(CityLand.Refusal(land, LaTrail(100f, 300f, 900f, 300f, 20f), old) == null, w, "narrower");
            Check(CityLand.Refusal(land, LaTrail(100f, 300f, 500f, 300f), old) == null, w, "back into the city");
            Check(CityLand.Refusal(land, LaTrail(100f, 300f, 1000f, 300f), old) == trail, w, "longer outside");
            Check(CityLand.Refusal(land, LaTrail(100f, 300f, 900f, 300f, 40f), old) == trail, w, "wider");
            Check(CityLand.Refusal(land, LaTrail(100f, 300f, 604f, 300f), LaTrail(100f, 300f, 580f, 300f)) == trail, w, "an inside trail 4 m over the border: no allowance");
            TrailShape bent = TrailEditRules.MoveNode(old, 0, new float2(100f, 340f), out int _);
            Check(bent != null && CityLand.Refusal(land, bent, old) == null, w, "the inside end moves, the outside part stays as it is");
            for (float at = 480f; at <= 520f; at += 1.7f)
            {
                TrailShape node = TrailEditRules.InsertNode(old, at, out int _);
                Check(node != null && CityLand.Refusal(land, node, old) == null && Math.Abs(land.OutsideM2(node) - land.OutsideM2(old)) < 0.1, w,
                      $"a node put in at {at:F1} m, beside the border");
            }
            TrailShape neck = LaNeck(800f);
            Check(Math.Abs(land.OutsideM2(neck) - 198.0 * 10.0) < 0.1, w, $"100 m wide in the city, a 10 m neck outside: {land.OutsideM2(neck):F1} m2");
            Check(CityLand.Refusal(land, neck, neck) == null && CityLand.Refusal(land, LaNeck(801f), neck) == trail && CityLand.Refusal(land, LaNeck(810f), neck) == trail, w,
                  "the neck gets no room from the wide run-out");
            TrailShape now = neck, slant = TrailRules.Line(new float2(400f, 200f), new float2(800f, 370f), 30f), split = slant;
            int refused = 0;
            for (int k = 1; k <= 20; k++)
            {
                TrailShape longer = LaNeck(800f + k);
                if (CityLand.Refusal(land, longer, now) != null)
                    refused++;
                else
                    now = longer;
                TrailShape more1 = TrailEditRules.InsertNode(split, 195f + 3.1f * k, out int _);
                Check(CityLand.Refusal(land, more1, split) == null, w, $"edit {k}: a node put in beside the border");
                split = more1;
            }
            Check(refused == 20 && ReferenceEquals(now, neck), w, $"20 edits in a row, 1 m longer each: {refused} refused");
            Check(Math.Abs(land.OutsideM2(split) - land.OutsideM2(slant)) < 0.2, w, "20 nodes put in: the area outside is the same");
            for (int k = 1; k <= 20; k++)
                if (CityLand.Refusal(land, LaNeck(800f + 0.04f * k), now) == null)
                    now = LaNeck(800f + 0.04f * k);
            Check(land.OutsideM2(now) - land.OutsideM2(neck) <= 20.0 * CityLand.SpareM2, w, $"20 edits of 4 cm add {land.OutsideM2(now) - land.OutsideM2(neck):F1} m2 at most");

            // TB-LA5
            w = "TB-LA5";
            TrailShape a = LaTrail(100f, 300f, 700f, 300f), b = LaTrail(700f, 300f, 1100f, 300f), joined = TrailEditRules.Join(a, b);
            Check(joined != null && CityLand.JoinRefusal(land, joined, a, b) == null, w, "two trails outside the city join: no more of them is outside");
            TrailShape thin = LaTrail(700f, 300f, 1100f, 300f, 12f), uneven = TrailEditRules.Join(a, thin);
            Check(uneven != null && CityLand.JoinRefusal(land, uneven, a, thin) == null, w, "two trails of other widths join there too");
            Check(CityLand.JoinRefusal(land, old, LaTrail(100f, 300f, 400f, 300f), LaTrail(420f, 300f, 580f, 300f)) == trail, w, "a join that reaches out of the city");

            // TB-LA6
            w = "TB-LA6";
            CoverageMask inner = LaBowl(300f, 100f, 560f, 300f), over = LaBowl(300f, 100f, 700f, 300f), more = LaBowl(300f, 100f, 760f, 300f);
            Check(CityLand.BowlRefusal(land, inner, null) == null && land.OutsideCells(inner) == 0, w, "a bowl inside the city");
            Check(CityLand.BowlRefusal(land, over, null) == bowl, w, "a new bowl over the border");
            Check(CityLand.BowlRefusal(land, over, over) == null && CityLand.BowlRefusal(land, over, more) == null && CityLand.BowlRefusal(land, inner, over) == null, w,
                  "an edit with no more cells outside");
            Check(CityLand.BowlRefusal(land, more, over) == bowl && CityLand.BowlRefusal(land, over, inner) == bowl, w, "an edit that adds cells outside");
            Check(land.OutsideCells(LaBowl(700f, 100f, 800f, 200f, CoverageRules.InsideValue - 1)) == 0, w, "the brush's soft rim is not the bowl");

            // TB-LA7
            w = "TB-LA7";
            var pieces = new List<TrailShape> { LaTrail(100f, 300f, 500f, 300f), old };
            byte g = TrailRules.TrailGroomed;
            Check(TrailPending.Blocker(pieces, g, 0, long.MaxValue, null, land, null, out int none) == trail && none == 0, w, "Create is off for a piece outside the city");
            Check(TrailPending.Blocker(pieces, g, 0, long.MaxValue, null, (CityLand)null, null, out int fee) == null && fee > 0, w, "every tile owned: Create may go");
            Check(TrailPending.Blocker(pieces, g, 0, 0L, null, land, null, out int _) == trail, w, "the land before the money");
            var road = new List<float2[]> { new[] { new float2(200f, 0f), new float2(200f, 600f) } };
            Check(TrailPending.Blocker(pieces, g, 0, long.MaxValue, road, land, null, out int _) == "REFUSE_HIGHWAY", w, "the highway refusal comes first");
            Check(TrailPending.Blocker(new List<TrailShape> { LaTrail(900f, 300f, 905f, 300f) }, g, 0, long.MaxValue, null, land, null, out int _) == "REFUSE_SHORT", w,
                  "the shape refusal comes first");
            CityLand bought = CityLand.Of(new List<float2[]> { tiles[1], tiles[2] });
            var known = new LandVerdicts();
            for (int k = 0; k < 3; k++)
                Check(TrailPending.Blocker(pieces, g, 0, long.MaxValue, null, land, null, out int _, known) == trail, w, "the kept verdict reads the same");
            Check(known.Asked == 2, w, $"nothing changed: each piece is asked once ({known.Asked})");
            var changed = new List<TrailShape> { pieces[0], LaTrail(100f, 300f, 550f, 300f) };
            Check(TrailPending.Blocker(changed, g, 0, long.MaxValue, null, land, null, out int _, known) == null && known.Asked == 3, w, "a changed piece is asked again, the other is not");
            Check(TrailPending.Blocker(pieces, g, 0, long.MaxValue, null, bought, null, out int _, known) == null && known.Asked == 5, w, "a bought tile asks every piece again");
            Check(CityLand.Refusal(bought, old) == null && CityLand.Refusal(bought, LaTrail(900f, 300f, 900f, 900f)) == trail, w, "the bought tile is open, the others stay closed");

            // TB-LA8
            w = "TB-LA8";
            CityLand wedge = CityLand.Of(new List<float2[]> { new[] { new float2(600f, 0f), new float2(1200f, 0f), new float2(1200f, 600f) } });
            Check(wedge.Outside(new float2(1000f, 100f)) && !wedge.Outside(new float2(700f, 500f)), w, "a three-cornered tile");
            const int n = 23;
            const float size = 623.3f, half = 0.5f * n * size;
            var open = new bool[n, n];
            var rings = new List<float2[]>();
            uint seed = 12345u;
            uint Next() => seed = seed * 1664525u + 1013904223u;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    if (!(open[i, j] = (Next() >> 16) % 3u == 0u))
                        rings.Add(LaTile(i * size - half, j * size - half, size));
            CityLand map = CityLand.Of(rings);
            int wrong = 0;
            for (int k = 0; k < 20000; k++)
            {
                int i = (int)((Next() >> 8) % (uint)n), j = (int)((Next() >> 8) % (uint)n);
                var p = new float2(i * size - half, j * size - half) + new float2(5f + (Next() >> 8) % 613u, 5f + (Next() >> 8) % 613u);
                if (map.Outside(p) == open[i, j])
                    wrong++;
            }
            Check(wrong == 0, w, $"{wrong} of 20000 points read the wrong owner");

            double cut = wedge.OutsideM2(LaTrail(700f, 50f, 1100f, 50f, 20f));   // the wedge holds z < x - 600: all of it here
            Check(Math.Abs(cut - 400.0 * 20.0) < 0.1, w, $"a corridor inside the three-cornered tile: {cut:F1} m2");
            cut = wedge.OutsideM2(LaTrail(700f, 100f, 1100f, 100f, 20f));   // its edge runs from (690, 90) to (710, 110)
            Check(Math.Abs(cut - (400.0 * 20.0 - 0.5 * 10.0 * 10.0)) < 0.1, w, $"a corridor across its slanted edge: {cut:F1} m2");

            // TB-LA10
            w = "TB-LA10";
            var one = new List<TrailShape> { LaTrail(565f, 100f, 565f, 500f) };
            var hosts = new[] { LaTrail(450f, 75f, 580f, 75f), LaTrail(600f, 505f, 600f, 700f) };
            var none2 = new List<float2>();
            List<LooseJoin> free = TrailJoinRules.JoinsOnto(one, new[] { g }, hosts, g, none2, none2);
            Check(free.Count == 1 && free[0].Both && CityLand.Refusal(land, free[0].Shape, one[0]) == trail, w, "both ends reach a new trail, the bottom's bend leaves the city");
            Func<int, TrailShape, bool> leaves = (i, s) => CityLand.Refusal(land, s, one[i]) != null;
            List<LooseJoin> kept = TrailJoinRules.JoinsOnto(one, new[] { g }, hosts, g, none2, none2, refused: leaves);
            Check(kept.Count == 1 && kept[0].AtStart && !kept[0].Both && kept[0].Shape.Pos[0].y < 80f && math.all(kept[0].Shape.Pos[kept[0].Shape.Count - 1] == new float2(565f, 500f)),
                  w, "the top joins, the bottom stays loose");
            var all = new List<TrailShape> { one[0], hosts[0], hosts[1] };
            var found = new List<LooseJoin>();
            int ends = TrailJoinRules.LooseEndsOf(0, all, new[] { g, g, g }, new long[] { 0, 1, 2 }, none2, none2, new List<TrailShape>(), new List<int>(), found, true, refused: leaves);
            Check(ends == 1 && found[0].AtStart, w, "Connect joins the same end");
            var liftTop = new List<float2> { new float2(580f, 92f) };
            var liftBottom = new List<float2> { new float2(598f, 504f) };
            var plan = new List<TrailShape> { LaTrail(580f, 100f, 580f, 500f) };
            PlannerTrailRules.SnapEnds(plan, null, liftTop, liftBottom);
            Check(CityLand.Refusal(land, plan[0]) == trail, w, "a planned trail's snap onto a lift beside the border leaves the city");
            plan[0] = LaTrail(580f, 100f, 580f, 500f);
            int snapped = PlannerTrailRules.SnapEnds(plan, null, liftTop, liftBottom, s => CityLand.Refusal(land, s) != null);
            Check(snapped == 1 && math.all(plan[0].Pos[0] == liftTop[0]) && math.all(plan[0].Pos[plan[0].Count - 1] == new float2(580f, 500f)) && CityLand.Refusal(land, plan[0]) == null,
                  w, "that end keeps its place, the top still snaps");
            TrailShape lone = LaTrail(580f, 100f, 580f, 500f);
            plan[0] = lone;
            Check(PlannerTrailRules.SnapEnds(plan, null, null, liftBottom, s => CityLand.Refusal(land, s) != null) == 0 && ReferenceEquals(plan[0], lone), w, "nothing left to snap: the trail as planned");

            // TB-LA9
            w = "TB-LA9";
            string make = CtSrc("TrailSystem.cs"), edit = CtSrc("TrailSystem.Edit.cs"), track = CtSrc("TrailSystem.TrackEarth.cs");
            Check(make.Contains("CityLand.Refusal(Land(), shape)") && make.Contains("ForgetLand();") && make.Contains("TakeLandTypes();"), w, "TrailSystem.Create");
            Check(edit.Contains("CityLand.Refusal(Land(), shape, old)") && edit.Contains("CityLand.JoinRefusal(Land(), j, sa, sb)"), w, "TrailSystem.Edit and JoinTrails");
            Check(CtCount(CtSrc("TrailSystem.Joins.cs"), "CityLand.Refusal(") == 2, w, "the joins at build and Connect");
            string joins = CtSrc("TrailSystem.Joins.cs"), pend = CtSrc("TrailStrokeToolSystem.Pending.cs"), tool = CtSrc("TrailStrokeToolSystem.cs");
            Check(CtCount(joins, "SetJoinRefusal(e, ") == 3 && track.Contains("SetJoinRefusal(e, "), w, "Connect tells the hub's row why, on a trail and on a cat track");
            Check(pend.Contains("m_PendingJoinsLand == m_Trails.LandRevision") && tool.Contains("m_Trails?.ForgetLand();"), w, "a bought tile refreshes the joins, the tool's start the tiles");
            Check(pend.Contains("selection.selectionType == Game.Tools.SelectionType.MapTiles") && tool.Contains("ClosedByStop();") && tool.Contains("Closed(kept);"), w,
                  "the map tile purchase keeps the pending trail");
            Check(CtSrc("QuickRunsToolSystem.Trails.cs").Contains("TrailRules.Refusal(s, roads) ?? CityLand.Refusal(land, s)"), w, "the planner's snaps ask what the build asks");
            Check(track.Contains("CityLand.Refusal(Land(), s)") && track.Contains("CityLand.Refusal(Land(), end.Shape, old)") &&
                  CtSrc("TrackBed.cs").Contains("obs.Outside = land.Outside;"), w, "cat tracks: the trail and the graded banks");
            Check(CtSrc("TrailSystem.PipeEarth.cs").Contains("obs.Outside = land.Outside;") && CtSrc("TrailSystem.Bowls.cs").Contains("LandRefusalOf(mask, except)"), w,
                  "the halfpipe's earthworks and the bowls");
            Check(CtSrc("TrailStrokeToolSystem.cs").Contains("CityLand.Refusal(m_Trails.Land(), shape)") && CtSrc("TrailStrokeToolSystem.cs").Contains("CityLand.Refusal(m_Trails.Land(), preview, m_DragOld)") &&
                  CtSrc("TrailStrokeToolSystem.Area.cs").Contains("m_Trails.LandRefusalOf(m_Paint, PaintTarget)"), w, "the readouts show it while drawing");
            Check(!CtSrc("TrailSystem.Convert.cs").Contains("CityLand") && !CtSrc("TrailConvertRules.cs").Contains("CityLand"), w, "the conversion of old runs never asks");
        }
    }
}
