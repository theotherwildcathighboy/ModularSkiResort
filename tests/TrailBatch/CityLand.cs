// The city limits (Systems/CityLand.cs): no new trail, bowl or grading on map tiles the city does not own. Cases:
// - TB-LA1 no unowned tile: no land object, nothing is refused
// - TB-LA2 Outside: the tiles, the slack at the border, no gap between two unowned tiles, the map's edge
// - TB-LA3 a new trail: inside, across the border, by one wall only, along the border within the slack
// - TB-LA4 edits of a trail a save holds outside: the same, less or elsewhere goes, more is refused; an inside trail gets no allowance
// - TB-LA5 the join of two trails counts what both had outside; TB-LA6 bowls by their cells
// - TB-LA7 the Create button's reason, the shape and highway refusals first, a bought tile
// - TB-LA8 rings that are no boxes; the lookup grid against a plain scan of 529 tiles. TB-LA9 the tools ask the rule (source)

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
            Check(land.OutsideM2(LaTrail(100f, 300f, 500f, 300f)) == 0.0 && Math.Abs(land.OutsideM2(far) - 400.0 * 30.0) < 5.0, w, $"the area outside: {land.OutsideM2(far):F1} m2");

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
                Check(node != null && CityLand.Refusal(land, node, old) == null, w, $"a node put in at {at:F1} m, beside the border");
            }

            // TB-LA5
            w = "TB-LA5";
            TrailShape a = LaTrail(100f, 300f, 700f, 300f), b = LaTrail(700f, 300f, 1100f, 300f), joined = TrailEditRules.Join(a, b);
            Check(joined != null && CityLand.JoinRefusal(land, joined, a, b) == null, w, "two trails outside the city join: no more of them is outside");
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

            // TB-LA9
            w = "TB-LA9";
            string make = CtSrc("TrailSystem.cs"), edit = CtSrc("TrailSystem.Edit.cs"), track = CtSrc("TrailSystem.TrackEarth.cs");
            Check(make.Contains("CityLand.Refusal(Land(), shape)") && make.Contains("ForgetLand();") && make.Contains("TakeLandTypes();"), w, "TrailSystem.Create");
            Check(edit.Contains("CityLand.Refusal(Land(), shape, old)") && edit.Contains("CityLand.JoinRefusal(Land(), j, sa, sb)"), w, "TrailSystem.Edit and JoinTrails");
            Check(CtCount(CtSrc("TrailSystem.Joins.cs"), "CityLand.Refusal(") == 2, w, "the joins at build and Connect");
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
