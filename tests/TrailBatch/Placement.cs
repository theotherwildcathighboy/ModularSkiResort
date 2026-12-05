// T336 (import slot 2026-12-04, docs/research/1.1/IMPORT-SLOT-REPORT.md findings 1-3 and is-gantry-4): sign placement polish, the pure
// rules of TrailSignRules.cs (Settle, SignObstacles, Relocate) and JunctionSignRules.cs (obstacles, trees, Merge, Unsigned). Cases:
// - TB-JS17 settle: the load's rating churn (the hash moves every check for 8 checks) makes ONE plan, SettleChecks after the last move;
//           a hash that never settles still plans every MaxWaitChecks; the planned hash plans no more
// - TB-JS18 obstacles: an oriented footprint's distance; a snow gun on the ideal gantry spot, a lodge on the branch side and a forest
//           move the gantry (clear of each by the T336 margins, a tree-free spot preferred); forest everywhere: the clear spot with the
//           fewest trees (NearTrees); a board keeps off its station's walls
// - TB-JS19 T7 signposts: a building on the signpost moves it (MovedForObstacles); lift lines along both walls by the fork no longer
//           drop it (the approach walk), so every decision point keeps a sign (Unsigned 0); a marker inside a footprint goes
// - TB-JS20 merge: rows that print the same blade (kind, arrow, symbol, name) are one; different names stay two

using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void PlacementTests()
        {
            JsSettle();
            JsObstacles();
            JsT7Keep();
            JsMerge();
        }

        private static SignObstacle Box(float2 c, float2 half, ObstacleKind kind = ObstacleKind.Building, float2 axis = default) =>
            new SignObstacle { Center = c, Half = half, Kind = kind, Axis = math.lengthsq(axis) > 0f ? math.normalize(axis) : new float2(1f, 0f) };

        private static SignObstacle Tree(float2 c) => new SignObstacle { Center = c, Kind = ObstacleKind.Tree };

        private static void JsSettle()
        {
            var s = new PlanSettle();
            int plans = 0, at = -1;
            // eight moves one check apart (the ratings arriving), then quiet
            for (int check = 0; check < 20; check++)
            {
                ulong h = check < 8 ? (ulong)(100 + check) : 107UL;
                if (TrailSignRules.Settle(ref s, h))
                {
                    plans++;
                    at = check;
                }
            }
            Check(plans == 1 && at == 7 + TrailSignRules.SettleChecks, "TB-JS17a", $"the load churn plans once, {TrailSignRules.SettleChecks} checks after the last move: {plans} plan(s), at check {at}");
            var busy = new PlanSettle();
            int busyPlans = 0;
            for (int check = 0; check < 3 * TrailSignRules.MaxWaitChecks; check++)
                if (TrailSignRules.Settle(ref busy, (ulong)(1000 + check)))
                    busyPlans++;
            Check(busyPlans == 3, "TB-JS17b", $"a hash that never settles still plans every {TrailSignRules.MaxWaitChecks} checks: {busyPlans}");
            bool again = TrailSignRules.Settle(ref s, 107UL) || TrailSignRules.Settle(ref s, 107UL);
            Check(!again, "TB-JS17c", "the planned hash plans no more");
        }

        private static float MinDistance(SignObstacles o, IEnumerable<float2> pts, ObstacleKind kind) =>
            pts.SelectMany(p => o.Items.Where(x => x.Kind == kind).Select(x => x.Distance(p))).DefaultIfEmpty(float.MaxValue).Min();

        private static float2[] GantryPoints(GantryPlan g)
        {
            JunctionSignRules.Posts(g, out float2 a, out float2 b);
            float half = g.Kind == GantryKind.G24 ? JunctionSignRules.Half24 : JunctionSignRules.Half18;
            float2 lat = JunctionSignRules.LateralOf(g.Yaw);
            return new[] { g.Pos, a, b, g.Pos + lat * half, g.Pos - lat * half };
        }

        private static void JsObstacles()
        {
            // the footprint distance: a 10 x 4 m box turned 90 degrees
            SignObstacle turned = Box(new float2(0f, 0f), new float2(5f, 2f), ObstacleKind.Building, new float2(0f, 1f));
            Check(Near(turned.Distance(new float2(0f, 7f)), 2f, 1e-3f) && Near(turned.Distance(new float2(4f, 0f)), 2f, 1e-3f) &&
                  turned.Distance(new float2(1f, 4f)) == 0f, "TB-JS18a", "an oriented footprint: 2 m past its long end, 2 m off its side, 0 inside");

            List<SignTrail> t = Branch();
            JunctionPlanOut plain = JPlan(t, out List<SignSpot> _, names: true);
            float2 ideal = plain.Gantries.Count == 1 ? plain.Gantries[0].Pos : float2.zero;

            // a snow gun on the ideal spot
            var gun = new SignObstacles();
            gun.Add(Box(ideal, new float2(0.8f, 0.8f), ObstacleKind.Prop));
            JunctionPlanOut g1 = JPlan(t, out List<SignSpot> _, names: true, obstacles: gun);
            Check(g1.Gantries.Count == 1 && MinDistance(gun, GantryPoints(g1.Gantries[0]), ObstacleKind.Prop) >= JunctionSignRules.GantryPropClearM - 1e-3f,
                "TB-JS18b", $"a snow gun on the ideal spot ({ideal}): the gantry stands {JunctionSignRules.GantryPropClearM} m clear " +
                            $"({(g1.Gantries.Count == 1 ? MinDistance(gun, GantryPoints(g1.Gantries[0]), ObstacleKind.Prop) : -1f):F2} m at {(g1.Gantries.Count == 1 ? g1.Gantries[0].Pos : float2.zero)})");

            // a lodge along the branch-side wall by the fork
            var lodge = new SignObstacles();
            lodge.Add(Box(new float2(30f, 285f), new float2(10f, 25f)));   // x 20..40, y 260..310
            JunctionPlanOut g2 = JPlan(t, out List<SignSpot> _, names: true, obstacles: lodge);
            Check(g2.Gantries.Count == 1 && MinDistance(lodge, GantryPoints(g2.Gantries[0]), ObstacleKind.Building) >= JunctionSignRules.GantryBuildingClearM - 1e-3f,
                "TB-JS18c", $"a lodge on the branch side: {JunctionSignRules.GantryBuildingClearM} m from its walls " +
                            $"({(g2.Gantries.Count == 1 ? MinDistance(lodge, GantryPoints(g2.Gantries[0]), ObstacleKind.Building) : -1f):F2} m at {(g2.Gantries.Count == 1 ? g2.Gantries[0].Pos : float2.zero)})");

            // forest on the branch side around the setback, open snow on the other wall
            var forest = new SignObstacles();
            for (float x = 17f; x <= 40f; x += 3f)
                for (float y = 250f; y <= 300f; y += 3f)
                    forest.Add(Tree(new float2(x, y)));
            JunctionPlanOut g3 = JPlan(t, out List<SignSpot> _, names: true, obstacles: forest);
            Check(g3.Gantries.Count == 1 && g3.NearTrees == 0 && forest.TreesNear(g3.Gantries[0].Pos, JunctionSignRules.TreeNearM) == 0, "TB-JS18d",
                $"forest on the branch side: a tree-free spot ({(g3.Gantries.Count == 1 ? g3.Gantries[0].Pos : float2.zero)}, near trees {g3.NearTrees})");

            // forest on both walls along the whole approach: the clear spot with the fewest trees, never on a trunk
            var dense = new SignObstacles();
            for (float x = -60f; x <= 60f; x += 4f)
                for (float y = 200f; y <= 300f; y += 4f)
                    if (math.abs(x) > 16f)
                        dense.Add(Tree(new float2(x, y)));
            JunctionPlanOut g4 = JPlan(t, out List<SignSpot> _, names: true, obstacles: dense);
            Check(g4.Gantries.Count == 1 && g4.NearTrees == 1 && MinDistance(dense, GantryPoints(g4.Gantries[0]), ObstacleKind.Tree) >= JunctionSignRules.GantryTrunkClearM - 1e-3f,
                "TB-JS18e", $"forest everywhere: it still stands, off every trunk, counted as beside trees ({g4.NearTrees})");

            // a board beside a long station building: off its walls
            var lifts = new List<SignLift> { new SignLift { Base = new float2(0f, 0f), Axis = new float2(0f, 1f), HasBase = true, Complete = true, Name = "Eagle" } };
            var stations = new List<float2> { new float2(0f, 0f) };
            var hall = new SignObstacles();
            hall.Add(Box(new float2(0f, -14f), new float2(11f, 14f)));   // the station hall: x -11..11, y -28..0
            var bj = new JunctionPlanOut();
            JunctionSignRules.Plan(new List<SignTrail>(), new List<SignDecision>(), lifts, null, stations, GradeScheme.NorthAmerican, true, null, null, true, true, bj, hall);
            Check(bj.Boards.Count == 1 && hall.Items[0].Distance(bj.Boards[0].Pos) >= JunctionSignRules.BoardBuildingClearM - 1e-3f, "TB-JS18f",
                $"a board keeps off its station's walls ({(bj.Boards.Count == 1 ? hall.Items[0].Distance(bj.Boards[0].Pos) : -1f):F2} m at {(bj.Boards.Count == 1 ? bj.Boards[0].Pos : float2.zero)})");
        }

        private static void JsT7Keep()
        {
            List<SignTrail> t = Branch();
            // a building on the signpost spot (16.5, 292)
            var shed = new SignObstacles();
            shed.Add(Box(new float2(18f, 292f), new float2(3f, 3f)));
            var spots = new List<SignSpot>();
            var report = new SignPlanOut();
            TrailSignRules.Plan(t, null, null, null, GradeScheme.NorthAmerican, spots, report, shed);
            SignSpot[] posts = Of(spots, SignKind.Signpost).ToArray();
            Check(posts.Length == 1 && report.MovedForObstacles == 1 && shed.Items[0].Distance(posts[0].Pos) >= TrailSignRules.ObstacleClearM - 1e-3f &&
                  posts.All(p => ClearOfTrails(t, p.Pos, 0.5f)), "TB-JS19a",
                $"a shed on the signpost: it moves {TrailSignRules.ObstacleClearM} m clear, outside the trails ({(posts.Length == 1 ? posts[0].Pos : float2.zero)}, moved {report.MovedForObstacles})");

            // lift lines along both walls by the fork (y 270..300): the T324 nudges (+-12 m along, +-8 m across) all failed; the approach walk finds open wall
            var lines = new List<float4> { new float4(20f, 268f, 20f, 300f), new float4(-20f, 268f, -20f, 300f) };
            JunctionPlanOut off = JPlan(t, out List<SignSpot> s2, lines: lines, gantries: false);
            SignSpot[] kept = Of(s2, SignKind.Signpost).ToArray();
            Check(kept.Length == 1 && kept.All(p => !TrailSignRules.NearLine(p.Pos, lines, TrailSignRules.SignLineClearM) && ClearOfTrails(t, p.Pos, 0.5f)) &&
                  off.Unsigned.Count == 0, "TB-JS19b",
                $"lines on both walls by the fork: the signpost walks up its approach and stays ({(kept.Length == 1 ? kept[0].Pos : float2.zero)}, unsigned {off.Unsigned.Count})");
            Check(kept.Length == 1 && math.abs(kept[0].Yaw - math.PI) < 1e-3f || kept.Length == 1 && math.abs(kept[0].Yaw + math.PI) < 1e-3f, "TB-JS19c",
                "the walked signpost still faces up the approach");

            // a trail whose owner turned its signs off is not counted unsigned
            List<SignTrail> offFlag = Branch(flagsA: TrailRules.FlagSignsOff);
            JunctionPlanOut none = JPlan(offFlag, out List<SignSpot> _, gantries: false);
            Check(none.Unsigned.Count == 0, "TB-JS19d", $"signs off by the player: not counted ({none.Unsigned.Count})");

            // a marker inside a footprint goes; one outside stays
            var spots3 = new List<SignSpot>();
            TrailSignRules.Plan(t, null, null, null, GradeScheme.NorthAmerican, spots3, null);
            SignSpot marker = Of(spots3, SignKind.Difficulty).First();
            var onMarker = new SignObstacles();
            onMarker.Add(Box(marker.Pos, new float2(2f, 2f)));
            var spots4 = new List<SignSpot>();
            TrailSignRules.Plan(t, null, null, null, GradeScheme.NorthAmerican, spots4, null, onMarker);
            Check(Of(spots4, SignKind.Difficulty).Count() == Of(spots3, SignKind.Difficulty).Count() - 1 &&
                  Of(spots4, SignKind.Difficulty).All(m => onMarker.Items[0].Distance(m.Pos) >= TrailSignRules.SmallClearM), "TB-JS19e", "a marker inside a footprint goes");
        }

        private static void JsMerge()
        {
            var rows = new List<BladeRow>
            {
                new BladeRow { Kind = RowKind.Trail, Side = BladeSide.L, Style = SignStyle.NaGreen, Target = 0 },
                new BladeRow { Kind = RowKind.Trail, Side = BladeSide.L, Style = SignStyle.NaGreen, Target = 1 },
                new BladeRow { Kind = RowKind.Trail, Side = BladeSide.R, Style = SignStyle.NaGreen, Target = 2 },
                new BladeRow { Kind = RowKind.Lift, Side = BladeSide.R, Style = SignStyle.None, Target = 0 },
                new BladeRow { Kind = RowKind.Lift, Side = BladeSide.R, Style = SignStyle.None, Target = 1 },
            };
            int gone = JunctionSignRules.Merge(rows);
            Check(gone == 2 && rows.Count == 3 && rows[0].Target == 0, "TB-JS20a", $"names off: two left green rows are one, two right lift rows are one ({gone} merged)");
            var named = new List<BladeRow>
            {
                new BladeRow { Kind = RowKind.Trail, Side = BladeSide.L, Style = SignStyle.NaGreen, Target = 0, Name = "Bunny Hop" },
                new BladeRow { Kind = RowKind.Trail, Side = BladeSide.L, Style = SignStyle.NaGreen, Target = 1, Name = "Meadow" },
                new BladeRow { Kind = RowKind.Trail, Side = BladeSide.L, Style = SignStyle.NaGreen, Target = 2, Name = "Meadow" },
            };
            int gone2 = JunctionSignRules.Merge(named);
            Check(gone2 == 1 && named.Count == 2, "TB-JS20b", $"names on: two names stay two, the same name twice is one ({gone2} merged)");
        }
    }
}
