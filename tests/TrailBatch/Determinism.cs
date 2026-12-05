// T338 (test slot 1, docs/research/1.1/TEST-SLOT-1-REPORT.md P2 / P3, board 5): one plan per city, every decision point signed, the
// whole footprint clear. The pure rules of TrailSignRules.cs (CanonicalOrder, Relocate's station and exit search, SignObstacles'
// rectangle, crown and corridor queries) and JunctionSignRules.cs (PlanAll, PlaceWide, the relaxed pass, Unsigned's reasons). Cases:
// - TB-JS21 determinism: the same layout (a fork, a lift top with two exits, a lift line, two lifts, trees, a fence, a lodge) planned by
//           PlanAll from 8 shuffled input orders (trails, names, stations, tops, lines, lifts, obstacles) gives the identical plan: every
//           spot, gantry, board and unsigned point (the field test's unsigned set moved between loads: (3, 4, 8), (3, 4), (4, 7))
// - TB-JS22 footprint: a trunk between the posts 1.8 m in front of the beam (gantry 8; T336's five points passed it), a crown over the
//           blades from a trunk 7 m away (gantry 4), a fence along the wall (gantry 7), a light mast 1.8 m behind a board (board 5): each
//           moves the sign, and the chosen spot keeps the clearance from the whole footprint
// - TB-JS23 stations: a lift top's T7 signpost that lands on a station moves off it (it was dropped: an unsigned decision point)
// - TB-JS24 reasons: a decision point buried in buildings is unsigned, and the [junction] reason names the candidates and their causes

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;
using Random = System.Random;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void DeterminismTests()
        {
            JsShuffle();
            JsFootprint();
            JsStationPost();
            JsReasons();
        }

        /// <summary>Every number of a plan's result, in order (two plans are the same plan when these match).</summary>
        internal static string Fingerprint(SignPlanResult r)
        {
            var sb = new StringBuilder();
            CultureInfo ic = CultureInfo.InvariantCulture;
            foreach (SignSpot s in r.Spots)
                sb.Append(string.Format(ic, "S{0}/{1}/{2:F3},{3:F3}/{4:F4}/{5}/{6};", s.Kind, s.Style, s.Pos.x, s.Pos.y, s.Yaw, s.Trail, s.Decision));
            foreach (SignDecision d in r.Report.Decisions)
                sb.Append(string.Format(ic, "D{0:F2},{1:F2}/{2}/{3}/{4}/{5};", d.Pos.x, d.Pos.y, d.Top, d.Approach, d.Owner, string.Join(",", d.Exits)));
            foreach (GantryPlan g in r.Junctions.Gantries)
                sb.Append(string.Format(ic, "G{0}/{1}/{2}/{3:F3},{4:F3}/{5:F4}/{6}/{7};", g.Decision, g.Kind, g.Width, g.Pos.x, g.Pos.y, g.Yaw,
                    string.Join(",", g.Front.Select(x => $"{x.Kind}{x.Target}{x.Side}{x.Name}")), string.Join(",", g.Back.Select(x => $"{x.Kind}{x.Target}{x.Side}{x.Name}"))));
            foreach (BoardPlan b in r.Junctions.Boards)
                sb.Append(string.Format(ic, "B{0}/{1:F3},{2:F3}/{3:F4};", b.Lift, b.Pos.x, b.Pos.y, b.Yaw));
            sb.Append("U").Append(string.Join(",", r.Junctions.Unsigned));
            return sb.ToString();
        }

        private static void Shuffle<T>(List<T> list, Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int k = rng.Next(i + 1);
                T x = list[i];
                list[i] = list[k];
                list[k] = x;
            }
        }

        /// <summary>The TB-JS21 layout as PlanAll inputs (fresh lists each call: PlanAll sorts them in place).</summary>
        private static SignPlanInput ShuffleLayout(Random rng, out List<SignObstacle> obstacles)
        {
            List<SignTrail> trails = Branch();
            List<SignTrail> loose = Loose();
            foreach (SignTrail t in loose)
                trails.Add(new SignTrail { Shape = TrailRules.Line(t.Shape.Pos[0] + new float2(1000f, 0f), t.Shape.Pos[t.Shape.Count - 1] + new float2(1000f, 0f), t.Shape.Width[0]),
                                           Kind = t.Kind, Flags = t.Flags, Band = t.Band, GradePct = t.GradePct });
            var input = new SignPlanInput { Scheme = GradeScheme.NorthAmerican, Names = true, Gantries = true, Boards = true };
            var names = new List<string>();
            for (int i = 0; i < trails.Count; i++)
                names.Add(i % 2 == 0 ? $"Trail {i}" : $"Long Winding Trail {i}");
            var idx = Enumerable.Range(0, trails.Count).ToList();
            if (rng != null)
                Shuffle(idx, rng);
            foreach (int i in idx)
            {
                input.Trails.Add(trails[i]);
                input.TrailNames.Add(names[i]);
            }
            input.Tops.Add(new float2(1000f, 0f));
            input.Stations.AddRange(new[] { new float2(1000f, 0f), new float2(1000f, -600f), new float2(-60f, 760f), new float2(-60f, 1300f) });
            input.Lines.AddRange(new[] { new float4(1000f, -600f, 1000f, 0f), new float4(-60f, 760f, -60f, 1300f), new float4(22f, 200f, 22f, 320f) });
            input.Lifts.Add(new SignLift { Base = new float2(1000f, -600f), Axis = new float2(0f, 1f), HasBase = true, Complete = true, Name = "Summit Chair" });
            input.Lifts.Add(new SignLift { Base = new float2(-60f, 760f), Axis = new float2(0f, 1f), HasBase = true, Complete = true, Name = "Valley Gondola" });
            obstacles = new List<SignObstacle>();
            for (int k = 0; k < 40; k++)
                obstacles.Add(new SignObstacle { Center = new float2(20f + 3f * (k % 8), 250f + 6f * (k / 8)), Axis = new float2(1f, 0f), Crown = 2.5f, Kind = ObstacleKind.Tree });
            obstacles.Add(Box(new float2(-30f, 270f), new float2(6f, 4f)));
            obstacles.Add(new SignObstacle { Center = new float2(-17f, 280f), Axis = new float2(0f, 1f), Half = new float2(20f, 0.3f), Kind = ObstacleKind.Net });
            if (rng != null)
            {
                Shuffle(input.Stations, rng);
                Shuffle(input.Lines, rng);
                Shuffle(input.Lifts, rng);
                Shuffle(obstacles, rng);
            }
            input.Obstacles = new SignObstacles();
            foreach (SignObstacle o in obstacles)
                input.Obstacles.Add(o);
            return input;
        }

        private static void JsShuffle()
        {
            var first = new SignPlanResult();
            JunctionSignRules.PlanAll(ShuffleLayout(null, out _), first);
            string want = Fingerprint(first);
            Console.WriteLine($"REPORT TB-JS21: {first.Report.Decisions.Count} decision point(s), {first.Junctions.Gantries.Count} gantr(ies), " +
                              $"{first.Junctions.Boards.Count} board(s), {first.Spots.Count} spot(s), unsigned {first.Junctions.Unsigned.Count}");
            Check(first.Junctions.Gantries.Count >= 2 && first.Junctions.Boards.Count == 2, "TB-JS21a", "the layout has gantries and both boards");
            int same = 0;
            var rng = new Random(338);
            for (int k = 0; k < 8; k++)
            {
                var r = new SignPlanResult();
                JunctionSignRules.PlanAll(ShuffleLayout(rng, out _), r);
                if (Fingerprint(r) == want)
                    same++;
            }
            Check(same == 8, "TB-JS21b", $"8 shuffled input orders plan the identical result: {same} of 8");
            // the order: CanonicalOrder sorts any permutation back to one list
            List<SignTrail> t = Branch().Concat(Loose()).ToList();
            int[] o1 = TrailSignRules.CanonicalOrder(t, null);
            List<SignTrail> rev = Enumerable.Reverse(t).ToList();
            int[] o2 = TrailSignRules.CanonicalOrder(rev, null);
            Check(Enumerable.Range(0, t.Count).All(i => ReferenceEquals(t[o1[i]].Shape, rev[o2[i]].Shape)), "TB-JS21c", "CanonicalOrder: a reversed list sorts to the same order");
            Check(first.Junctions.Unsigned.Count == 0, "TB-JS21d", $"every decision point signed: {string.Join(" | ", first.Junctions.UnsignedWhy)}");
        }

        /// <summary>The gantry's footprint rectangle (center, lateral axis, half extents) as the rules test it.</summary>
        private static void Footprint(GantryPlan g, out float2 lat, out float2 half)
        {
            lat = JunctionSignRules.LateralOf(g.Yaw);
            half = new float2(g.Kind == GantryKind.G24 ? JunctionSignRules.Half24 : JunctionSignRules.Half18, JunctionSignRules.GantryHalfDepthM);
        }

        private static void JsFootprint()
        {
            List<SignTrail> t = Branch();
            // the ideal spot (TB-JS6): (17.83, 284), facing uphill (-y): the reader stands at -y, the lateral axis is x
            var ideal = new float2(15f + JunctionSignRules.WallGapM + JunctionSignRules.Half18, 300f - JunctionSignRules.GantrySetbackM);
            // (a) gantry 8: a trunk 0.3 m off the center sideways, 1.77 m toward the reader (1.8 m from the center: T336's points passed it)
            var between = new SignObstacles();
            between.Add(new SignObstacle { Center = ideal + new float2(-0.3f, -1.77f), Axis = new float2(1f, 0f), Kind = ObstacleKind.Tree });
            Check(!between.Blocked(ideal, 0f, 0f, JunctionSignRules.GantryTrunkClearM) &&
                  between.BlockedRect(ideal, new float2(1f, 0f), new float2(JunctionSignRules.Half18, JunctionSignRules.GantryHalfDepthM),
                      new ObstacleClear(0f, 0f, JunctionSignRules.GantryTrunkClearM, 0f)), "TB-JS22a",
                "the trunk 1.8 m from the center passes a point test and fails the footprint test");
            JunctionPlanOut j = JPlan(t, out _, obstacles: between);
            GantryPlan g = j.Gantries.FirstOrDefault();
            bool far = false;
            if (g != null)
            {
                Footprint(g, out float2 lat, out float2 half);
                far = between.Items.All(o => o.GapToRect(g.Pos, lat, half) >= JunctionSignRules.GantryTrunkClearM - 1e-3f);
            }
            Check(g != null && math.distance(g.Pos, ideal) > 0.5f && far, "TB-JS22b",
                $"the gantry moves and keeps 1.5 m from the trunk to its whole footprint: {(g != null ? g.Pos : float2.zero)}");
            // (b) gantry 4: a big crown (7 m) from a trunk 7.1 m behind the ideal spot (downhill side, off the trail)
            var crown = new SignObstacles();
            crown.Add(new SignObstacle { Center = ideal + new float2(1f, 7f), Axis = new float2(1f, 0f), Crown = 7f, Kind = ObstacleKind.Tree });
            JunctionPlanOut jc = JPlan(t, out _, obstacles: crown);
            GantryPlan gc = jc.Gantries.FirstOrDefault();
            int over = -1;
            if (gc != null)
            {
                Footprint(gc, out float2 lat, out float2 half);
                over = crown.CrownsOver(gc.Pos, lat, half, JunctionSignRules.CrownMarginM);
            }
            Check(gc != null && over == 0, "TB-JS22c", $"no crown over the blades: {(gc != null ? gc.Pos : float2.zero)}, {over} crown(s)");
            // (c) gantry 7: a fence along the branch-side wall, 2 m outside it, from y 200 to 330
            var fence = new SignObstacles();
            fence.Add(new SignObstacle { Center = new float2(17f, 265f), Axis = new float2(0f, 1f), Half = new float2(65f, 0.3f), Kind = ObstacleKind.Net });
            JunctionPlanOut jf = JPlan(t, out List<SignSpot> sf, obstacles: fence);
            GantryPlan gf = jf.Gantries.FirstOrDefault();
            float gap = -1f;
            if (gf != null)
            {
                Footprint(gf, out float2 lat, out float2 half);
                gap = fence.Items[0].GapToRect(gf.Pos, lat, half);
            }
            Check(gf != null && gap >= JunctionSignRules.GantryNetClearM - 1e-3f, "TB-JS22d",
                $"the gantry keeps {JunctionSignRules.GantryNetClearM} m from the fence: {gap:F2} m at {(gf != null ? gf.Pos : float2.zero)}");
            Check(sf.Where(x => x.Kind == SignKind.Pole).All(x => fence.Items[0].Distance(x.Pos) >= TrailSignRules.SmallClearM), "TB-JS22e",
                "no edge pole in the fence");
            // (d) board 5: a light mast 1.8 m behind the board's first spot
            var station = new float2(0f, 700f);
            var lifts = new List<SignLift> { new SignLift { Base = station, Axis = new float2(0f, 1f), HasBase = true, Complete = true } };
            JunctionPlanOut jb0 = JPlan(t, out _, stations: new List<float2> { station }, lifts: lifts);
            BoardPlan b0 = jb0.Boards.FirstOrDefault();
            Check(b0 != null, "TB-JS22f", "a board without the mast");
            if (b0 == null)
                return;
            float2 behind = -new float2(math.sin(b0.Yaw), math.cos(b0.Yaw));   // the board faces its reader: the mast stands on the other side
            var mast = new SignObstacles();
            mast.Add(Box(b0.Pos + behind * 1.8f, new float2(0.25f, 0.25f), ObstacleKind.Prop));
            JunctionPlanOut jb = JPlan(t, out _, stations: new List<float2> { station }, lifts: lifts, obstacles: mast);
            BoardPlan b = jb.Boards.FirstOrDefault();
            float bgap = b == null ? -1f : mast.Items[0].GapToRect(b.Pos, JunctionSignRules.LateralOf(b.Yaw), new float2(JunctionSignRules.BoardHalf, JunctionSignRules.BoardHalfDepthM));
            Check(b != null && bgap >= JunctionSignRules.BoardPropClearM - 1e-3f, "TB-JS22g",
                $"the board moves off the mast: {bgap:F2} m from its footprint (was {math.distance(b0.Pos, b0.Pos + behind * 1.8f):F1} m from the center)");
        }

        private static void JsStationPost()
        {
            var top = new List<float2> { new float2(0f, 0f) };
            List<SignTrail> t = Loose();
            var spots = new List<SignSpot>();
            var report = new SignPlanOut();
            TrailSignRules.Plan(t, top, top, null, GradeScheme.NorthAmerican, spots, report, null);
            SignSpot[] posts = Of(spots, SignKind.Signpost).Where(p => report.Decisions[p.Decision - 1].Top).ToArray();
            Check(posts.Length == 1, "TB-JS23a", $"the lift top's signpost: {posts.Length}");
            if (posts.Length != 1)
                return;
            // a second station (a lift's base, say) right where that signpost stands
            var stations = new List<float2> { top[0], posts[0].Pos + new float2(2f, 0f) };
            TrailSignRules.Plan(t, stations, top, null, GradeScheme.NorthAmerican, spots, report, null);
            var j = new JunctionPlanOut();
            JunctionSignRules.Unsigned(t, report.Decisions, spots, j, report);
            SignSpot[] moved = Of(spots, SignKind.Signpost).Where(p => report.Decisions[p.Decision - 1].Top).ToArray();
            Check(moved.Length == 1 && report.MovedForStations == 1 && stations.All(s => math.distance(moved[0].Pos, s) >= TrailSignRules.StationClearM - 1e-3f),
                "TB-JS23b", $"it moves off the station (moved {report.MovedForStations}, dropped {report.DroppedForStations})");
            Check(j.Unsigned.Count == 0, "TB-JS23c", $"no unsigned decision point: {string.Join(" | ", j.UnsignedWhy)}");
        }

        private static void JsReasons()
        {
            List<SignTrail> t = Branch();
            var city = new SignObstacles();
            for (int x = -12; x <= 12; x++)
                for (int y = -12; y <= 12; y++)
                    city.Add(Box(new float2(8f * x, 300f + 8f * y), new float2(3.5f, 3.5f)));
            JunctionPlanOut j = JPlan(t, out _, obstacles: city, names: true, trailNames: new List<string> { "A", "B" });
            JunctionSignRules.Unsigned(t, s_LastReport.Decisions, s_LastSpots, j, s_LastReport);
            Console.WriteLine($"REPORT TB-JS24: {string.Join(" | ", j.UnsignedWhy)}");
            Check(j.Unsigned.Count == 1 && j.UnsignedWhy.Count == 1 && j.UnsignedWhy[0].Contains("spot(s) tried") && j.UnsignedWhy[0].Contains("in an obstacle"),
                "TB-JS24a", "a decision point buried in buildings is unsigned, with the gantry's and the signpost's rejected candidates");
        }
    }
}
