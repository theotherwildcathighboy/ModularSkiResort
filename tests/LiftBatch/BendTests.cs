// Plan bends at lift towers (docs: lift-alignment-2026-11-02 C6 / F6, geometry limits warn, never refuse: DECISIONS 600): the census row's
// sharpest tower bend (LiftCensus.MeasureBends: BendDeg / BendTower / BendNode / BendAt), the hub's number for it
// (LiftCensus.BendWarnTenths) and the lift tool's joint check (LiftLineInput.JoinBendWarnDeg). Where-tags `bend/...`, BT-1..BT-10.
// Pinned:
// - A straight line has no bend.
// - LiftCensus.MeasureBends measures the bend only at a line tower between two of the row's edges (never a station
//   connection node, never a node without a tower).
// - The tower number is the tile number (towers count from the base station. A fragment without the base counts from its dead end).
// - Edge direction does not matter.
// - A moved tower bumps Revision.
// - At or under LiftAlignMath.BendWarnDeg nothing warns. Just over it, the hub reads 5.1.

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    internal static class BendTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Bt1Straight();
            Bt2BentTower();
            Bt3Threshold();
            Bt4WarnTenths();
            Bt5NoTowerSkipped();
            Bt6EdgeDirection();
            Bt7OpenFragment();
            Bt8StationNodeNeverMeasured();
            Bt9Revision();
            Bt10ToolJoint();
            Bt11TrainLimit();
            Bt12LowSpan();
            Bt12bLowSpanRule();
            Bt12cCheckAndFitOneRule();
        }

        private static LiftCensus.Row Only(Program.World w, string where)
        {
            w.Build();
            Check(w.Census.Rows.Count == 1, where, "one row, got " + w.Census.Rows.Count);
            return w.Census.Rows.Count > 0 ? w.Census.Rows[0] : default;
        }

        /// <summary>The reference lift (Program.StraightLift) with tower <paramref name="node"/> moved <paramref name="dx"/> m sideways.</summary>
        private static Program.World Bent(int node, float dx)
        {
            Program.World w = Program.StraightLift();
            float3 a = w.Tip(1), b = w.Tip(2);
            int k = node - 200;
            w.Node(node, math.lerp(a, b, k / 5f) + new float3(dx, 8f, 0f));
            return w;
        }

        private static float3 TowerPos(Program.World w, int node, float dx)
        {
            float3 a = w.Tip(1), b = w.Tip(2);
            return math.lerp(a, b, (node - 200) / 5f) + new float3(dx, 8f, 0f);
        }

        private static void Bt1Straight()
        {
            const string W = "bend/BT-1 straight";
            LiftCensus.Row r = Only(Program.StraightLift(), W);
            Check(r.State == LiftCensus.State.Complete, W, "complete");
            Check(r.BendDeg < 1e-3f, W, "no bend on a straight line, got " + r.BendDeg);
            Check(LiftCensus.BendWarnTenths(r.BendDeg) == 0, W, "no warning");
        }

        private static void Bt2BentTower()
        {
            const string W = "bend/BT-2 bent tower 3";
            Program.World w = Bent(203, 10f);
            LiftCensus.Row r = Only(w, W);
            float want = LiftAlignMath.PlanBendDeg(TowerPos(w, 202, 0f), TowerPos(w, 203, 10f), TowerPos(w, 204, 0f));
            Check(math.abs(r.BendDeg - want) < 1e-3f, W, $"BendDeg {r.BendDeg:F3}, want {want:F3}");
            Check(want > 9.5f && want < 10.5f, W, $"the case turns about 10 deg ({want:F2})");
            Check(r.BendTower == 3, W, "tower 3 from the base, got " + r.BendTower);
            Check(r.BendNode == Program.R(203), W, "node 203, got " + r.BendNode);
            Check(math.distance(r.BendAt, TowerPos(w, 203, 10f)) < 1e-3f, W, "BendAt = the tower node");
            Check(r.State == LiftCensus.State.Complete, W, "a bend never changes the state");
            Check(LiftCensus.BendWarnTenths(r.BendDeg) == (int)math.ceil(want * 10f - 1e-3f), W, "hub tenths rounded up");
        }

        private static void Bt3Threshold()
        {
            const string W = "bend/BT-3 threshold";
            // Tower 3 moved d: its neighbors turn atan(d / 115.2) each, tower 3 twice that. 4.9 deg at tower 3 warns nowhere.
            float spacing = 576f / 5f;
            float dUnder = spacing * math.tan(math.radians(4.9f * 0.5f));
            LiftCensus.Row r = Only(Bent(203, dUnder), W);
            Check(r.BendDeg > 4.8f && r.BendDeg < 5f, W, $"4.9 deg case, got {r.BendDeg:F3}");
            Check(LiftCensus.BendWarnTenths(r.BendDeg) == 0, W, "at or under 5 deg: no warning");
            float dOver = spacing * math.tan(math.radians(5.2f * 0.5f));
            r = Only(Bent(203, dOver), W);
            Check(LiftCensus.BendWarnTenths(r.BendDeg) == 53 || LiftCensus.BendWarnTenths(r.BendDeg) == 52, W,
                $"5.2 deg reads 5.2 (rounded up), got {LiftCensus.BendWarnTenths(r.BendDeg)} for {r.BendDeg:F4}");
        }

        private static void Bt4WarnTenths()
        {
            const string W = "bend/BT-4 tenths";
            Check(LiftCensus.BendWarnTenths(0f) == 0 && LiftCensus.BendWarnTenths(5f) == 0, W, "0 and exactly 5: none");
            Check(LiftCensus.BendWarnTenths(5.0001f) == 51, W, "just over 5 reads 5.1, never 5.0");
            Check(LiftCensus.BendWarnTenths(6f) == 60, W, "6 reads 6.0");
            Check(LiftCensus.BendWarnTenths(12.34f) == 124, W, "12.34 reads 12.4");
            Check(LiftCensus.BendWarnTenths(float.NaN) == 0, W, "NaN: none");
            Check(LiftAlignMath.BendWarnDeg == 5f, W, "the owner's 5 deg");
        }

        private static void Bt5NoTowerSkipped()
        {
            const string W = "bend/BT-5 node without a tower";
            Program.World w = Bent(203, 10f);
            w.SetTower(202, false);
            LiftCensus.Row r = Only(w, W);
            Check(r.BendNode == Program.R(203), W, "the bend at 203 still counts, got " + r.BendNode);
            Check(r.BendTower == 2, W, "203 is the second tower once 202 has none, got " + r.BendTower);
            w.SetTower(203, false);
            r = Only(w, W);
            Check(r.BendNode != Program.R(203), W, "a node without a tower is never measured");
            Check(LiftCensus.BendWarnTenths(r.BendDeg) == 0, W, $"its neighbors turn under 5 deg ({r.BendDeg:F2})");
        }

        private static void Bt6EdgeDirection()
        {
            const string W = "bend/BT-6 edge direction";
            Program.World w = Bent(203, 10f);
            // Same line, every section drawn top to base.
            for (int k = 0; k < 5; k++)
                w.Edge(101 + k, 201 + k, 200 + k);
            LiftCensus.Row r = Only(w, W);
            Check(r.BendNode == Program.R(203) && r.BendTower == 3, W, $"tower 3 / node 203, got {r.BendTower} / {r.BendNode}");
        }

        private static void Bt7OpenFragment()
        {
            const string W = "bend/BT-7 open line";
            Program.World w = Bent(204, 10f);
            w.Build();           // the complete lift first, so the fragments keep its key (Open, not two new lines)
            w.RemoveEdge(103);   // 202-203 gone: the base fragment 200..202, the top fragment 203..205
            LiftCensus.Row r = Only(w, W);
            Check(r.State == LiftCensus.State.Open, W, "open, got " + r.State);
            Check(r.BendNode == Program.R(204), W, "the bend at 204, got " + r.BendNode);
            Check(r.BendTower == 1, W, "the top fragment counts from its dead end (203): 204 is its tower 1, got " + r.BendTower);
        }

        private static void Bt8StationNodeNeverMeasured()
        {
            const string W = "bend/BT-8 station node";
            // Tower 1 far to the side: the line turns hard at the base stub node 200, which is never measured. Node 201 is measured.
            Program.World w = Bent(201, 40f);
            LiftCensus.Row r = Only(w, W);
            Check(r.BendNode == Program.R(201), W, "the sharpest measured node is tower 1, got " + r.BendNode);
            float atTower1 = LiftAlignMath.PlanBendDeg(w.Tip(1), TowerPos(w, 201, 40f), TowerPos(w, 202, 0f));
            Check(math.abs(r.BendDeg - atTower1) < 1e-3f, W, $"BendDeg {r.BendDeg:F2} = tower 1's {atTower1:F2}");
        }

        private static void Bt11TrainLimit()
        {
            const string W = "bend/BT-11 train limit";
            // No tower past its train: nothing. Two past: the row names the one furthest past, numbered like the bend (tile order).
            Program.World w = Program.StraightLift();
            LiftCensus.Row r = Only(w, W);
            Check(r.TrainTower == 0 && r.TrainNode.IsNull && r.TrainOverDeg == 0f, W, "no train past its limits on a straight line");
            w.SetTrainOver(202, 3f);
            w.SetTrainOver(204, 7.5f);
            r = Only(w, W);
            Check(r.TrainTower == 4 && r.TrainNode == Program.R(204), W, $"tower 4 / node 204 (7.5 over), got {r.TrainTower} / {r.TrainNode}");
            Check(math.abs(r.TrainOverDeg - 7.5f) < 1e-6f, W, "TrainOverDeg 7.5, got " + r.TrainOverDeg);
            Check(math.distance(r.TrainAt, TowerPos(w, 204, 0f)) < 1e-3f, W, "TrainAt = the tower node");
            Check(r.State == LiftCensus.State.Complete && r.BendTower == 0 || r.BendDeg < 1e-3f, W, "a train limit changes neither state nor bend");
            // A station connection node is never a line tower, whatever its figure.
            Program.World s = Program.StraightLift();
            s.SetTrainOver(200, 9f);
            r = Only(s, W);
            Check(r.TrainTower == 0, W, "the base stub node counted, tower " + r.TrainTower);
            // The row's signature moves with the figure (the hub refreshes).
            Program.World a = Program.StraightLift();
            a.Build();
            int rev = a.Census.Revision;
            a.SetTrainOver(203, 2f);
            a.Build();
            Check(a.Census.Revision != rev, W, "a tower going past its train's limits does not bump Revision");
        }

        /// <summary>r55 (field r49, Corwen, game 1.7): the planner plans spans to exactly the floor and the fit keeps a line within
        /// LiftTowerPlanner.KeepTolM of it, but the hub warned at 0.1 m under the floor. "Gully Express" (fixed grip, floor 3 m) measured 2.5 m live
        /// (log: LiftLowSpan detail=25) and the hub read "chairs pass 3 m above the ground": vanilla's Unit.Height writes whole meters
        /// (installed index.js: toFixed(0)) or whole feet (x 3.28084). Oracles: the field figures and the display arithmetic, by hand.</summary>
        /// <summary>r58 (Lift 4, r56 field test): the problem check logged "worst 2.27 m above the ground on edge 569944:1 at (-1311,
        /// -2697)" while the fit kept the same line with "min floor margin +0.1 m; every span clear". The rule is one: the same floor,
        /// tolerance, carrier drop and station approach on both sides (pinned here and in the sources). The inputs differ (the real HV
        /// lanes and the terrain under each carrier vs the fit's rope model over its ground profile); which one is unverified, so the
        /// check now logs its worst sample's inputs and the fit logs its model of the line when the check flags it.</summary>
        private static void Bt12cCheckAndFitOneRule()
        {
            const string W = "bend/BT-12c check and fit, one rule";
            LiftTowerPlanConstants dq = LiftTowerPlanConstants.For("detachable");
            // The fit's verdict at +0.1 m (carrier 3.1 m over the high side) keeps and never warns; the check's 2.27 m warns.
            Check(!LiftTowerPlanner.LowSpan(dq.FloorM + 0.1f, dq.FloorM) && LiftTowerPlanner.LowSpan(2.27f, dq.FloorM), W,
                  "the logged pair: +0.1 m margin is clear, 2.27 m warns, under one rule");
            Check(dq.ApproachFloor(dq.StationClearM) == dq.FloorM && dq.ApproachFloor(0f) == 0f, W,
                  "the fit's station approach ends at StationClearM, where the check's station skip ends");
            Check(Math.Abs(LiftTowerPlanner.ChordOffsetM(new float2(0f, 0f), new float2(10f, 0f), new float2(5f, 2f)) - 2f) < 1e-5f &&
                  Math.Abs(LiftTowerPlanner.ChordOffsetM(new float2(0f, 0f), new float2(10f, 0f), new float2(5f, -2.6f)) + 2.6f) < 1e-5f &&
                  LiftTowerPlanner.ChordOffsetM(new float2(1f, 1f), new float2(1f, 1f), new float2(5f, 5f)) == 0f, W, "the chord offset: left +, right -, a point chord 0");
            // The words of the worst sample (an illustrative rope y and ground: the field log did not carry them).
            string text = LiftTowerPlanner.LowSpanDetailText(2.27f, 846.00f, 828.65f, 861.22f, dq.CarrierDropM, 846.00f - dq.CarrierDropM - 2.27f,
                                                             90f, 34f, 2.6f);
            Check(text == "2.27 m above the ground: rope y 846.00 (lane ends 828.65 / 861.22), carrier drop " + dq.CarrierDropM.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                          ", ground " + (846.00f - dq.CarrierDropM - 2.27f).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                          ", 90 m from the start node, 34 m from the end node, 2.6 m off the node chord", W, "detail text: " + text);
            string clr = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/LiftClearanceSystem.cs"));
            string fit = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/LiftTowerFitSystem.cs"));
            Check(clr.Contains("LiftTowerPlanner.LowSpan(clear, c)") && clr.Contains("< c.StationClearM)") &&
                  clr.Contains("rope.y - c.CarrierDropM") && clr.Contains("[{DetailText(we)}]"), W,
                  "the check uses the planner's rule, approach and drop, and logs its worst sample's inputs");
            Check(fit.Contains("LogCheckDisagreement(head, path, cum, sampler, c, before, plan, fit.Mode);") && fit.Contains("ModelAtCheck(path, i, e, low, cum, sampler, c, before)") && fit.Contains("before.AppendLog(sb, head + \" (as it stands)\");"),
                  W, "the fit logs its model of the line when the check flags it (r61: and its model at the check's worst sample, lane lateral and anchors)");
        }

        private static void Bt12bLowSpanRule()
        {
            const string W = "bend/BT-12b low-span rule";
            float fg = LiftTowerPlanConstants.For("fixedGrip").FloorM, dq = LiftTowerPlanConstants.For("detachable").FloorM;
            float gd = LiftTowerPlanConstants.For("gondola").FloorM, tram = LiftTowerPlanConstants.For("tram").FloorM;
            Check(fg == 3f && dq == 3f && gd == 3f && tram == 5f, W, $"floors FG/DQ/GD 3 m, tram 5 m; got {fg}/{dq}/{gd}/{tram}");
            Check(LiftTowerPlanner.LowSpanTolM == LiftTowerPlanner.KeepTolM, W, "the warning's tolerance is the fit's keep tolerance");
            // the ground rose under a line: it is fitted again once, not at every pass that finds it low
            Check(LiftTowerPlanner.SpanSank(float.NaN, 2.2f) && LiftTowerPlanner.SpanSank(2.4f, 2.1f) && !LiftTowerPlanner.SpanSank(2.2f, 2.2f) && !LiftTowerPlanner.SpanSank(2.2f, 2.1f) &&
                  !LiftTowerPlanner.SpanSank(2.0f, 2.3f), W, "a new low span, one that sank further, the same one, live noise, one that rose");
            string pass = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/LiftClearanceSystem.cs"));
            string fits = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/LiftTowerFitSystem.cs"));
            Check(pass.IndexOf("?.GroundRose(sank);", StringComparison.Ordinal) > 0 && pass.IndexOf("?.GroundRose(sank);", StringComparison.Ordinal) < pass.IndexOf("RequestBuild(\"low spans\")", StringComparison.Ordinal) &&
                  fits.Contains("m_Pending.Add((comps[c], baseline && !rose));"), W, "the lines are handed over before the census build that queues them, and the load's keep does not stop them");
            // The field figures (r49 Corwen; DECISIONS 588's bridge cases)
            Check(!LiftTowerPlanner.LowSpan(2.5f, fg), W, "Gully Express 2.5 m (FG, the planner's own line within KeepTolM): no warning");
            Check(!LiftTowerPlanner.LowSpan(2.59f, fg), W, "2.59 m (detail 25 rounds down from up to 2.59): no warning");
            Check(!LiftTowerPlanner.LowSpan(fg, fg) && !LiftTowerPlanner.LowSpan(fg - 0.1f, fg), W, "a span planned to exactly the floor (margin +0.0) and 0.1 m of live noise: no warning");
            Check(LiftTowerPlanner.LowSpan(2.27f, dq), W, "Lift 4 2.27 m (DQ, 0.73 m under): still warns");
            Check(LiftTowerPlanner.LowSpan(1.47f, tram), W, "588: the tram's cabins 1.47 m over a 5 m floor (the deeper sag): still warns");
            Check(LiftTowerPlanner.LowSpan(1.9f, fg) && LiftTowerPlanner.LowSpan(1.55f, fg), W, "588: terrain raised under an FG span (1.9 / 1.55 m): still warns");
            Check(LiftTowerPlanner.LowSpan(-2f, fg), W, "below the ground: warns");
            // Every margin the fit keeps (KeepClear: >= -KeepTolM) never warns; just past it warns.
            for (float m = -LiftTowerPlanner.KeepTolM; m <= 2f; m += 0.01f)
                if (LiftTowerPlanner.LowSpan(fg + m + 1e-4f, fg))
                {
                    Check(false, W, "a margin the fit keeps warns: " + m);
                    break;
                }
            Check(LiftTowerPlanner.LowSpan(fg - LiftTowerPlanner.KeepTolM - 0.01f, fg), W, "0.01 m past the keep tolerance warns");
            // What the hub shows (LiftCensus.LowTenths, then vanilla's Unit.Height): every warned figure reads under the floor in both unit systems.
            foreach (float floor in new[] { fg, tram })
            {
                int bad = 0;
                string first = "";
                for (int cm = 1; cm < 600; cm++)
                {
                    float clear = cm / 100f;
                    if (!LiftTowerPlanner.LowSpan(clear, floor))
                        continue;
                    double shownM = LiftCensus.LowTenths(clear) / 10.0;
                    bool metric = Math.Floor(shownM + 0.5) < Math.Floor(floor + 0.5);
                    bool feet = Math.Floor(shownM * 3.28084 + 0.5) < Math.Floor(floor * 3.28084 + 0.5);
                    if (!metric || !feet)
                    {
                        if (bad++ == 0)
                            first = $"{clear:F2} m reads {Math.Floor(shownM + 0.5)} m / {Math.Floor(shownM * 3.28084 + 0.5)} ft";
                    }
                }
                Check(bad == 0, W, $"floor {floor} m: every warned span reads under the floor in m and ft ({bad} do not; first {first})");
            }
        }

        private static void Bt12LowSpan()
        {
            const string W = "bend/BT-12 low span";
            // Every span clears the floor: nothing. Two low spans: the row keeps the lowest, named by the towers at its ends (tile order).
            Program.World w = Program.StraightLift();
            LiftCensus.Row r = Only(w, W);
            Check(!r.LowSpan && r.LowEdge.IsNull && r.LowFrom == 0 && r.LowTo == 0, W, "no low span on a clear line");
            w.SetLow(102, 2.4f);   // towers 1-2
            w.SetLow(104, 1.2f);   // towers 3-4
            r = Only(w, W);
            Check(r.LowSpan && r.LowEdge == Program.R(104), W, $"edge 104 (1.2 m), got {r.LowEdge}");
            Check(r.LowFrom == 3 && r.LowTo == 4, W, $"between towers 3 and 4, got {r.LowFrom} and {r.LowTo}");
            Check(math.abs(r.LowClearM - 1.2f) < 1e-6f, W, "LowClearM 1.2, got " + r.LowClearM);
            Check(r.State == LiftCensus.State.Complete, W, "a low span does not change the state");
            // The station spans: base to tower 1 reads 0 / 1, tower 4 to the top reads 4 / 0.
            Program.World b = Program.StraightLift();
            b.SetLow(101, 0.5f);
            r = Only(b, W);
            Check(r.LowFrom == 0 && r.LowTo == 1, W, $"base span: 0 / 1, got {r.LowFrom} / {r.LowTo}");
            Program.World t = Program.StraightLift();
            t.SetLow(105, -2f);
            r = Only(t, W);
            Check(r.LowFrom == 4 && r.LowTo == 0, W, $"top span: 4 / 0, got {r.LowFrom} / {r.LowTo}");
            Check(LiftCensus.LowTenths(r.LowClearM) == 0, W, "below the ground reads 0 tenths");
            Check(LiftCensus.LowTenths(2.85f) == 28 && LiftCensus.LowTenths(1.2f) == 12 && LiftCensus.LowTenths(0.04f) == 0, W,
                  "tenths round down: 2.85 -> 28, 1.2 -> 12, 0.04 -> 0");
            // A missing tower between: the span still ends at the next tower with a number.
            Program.World m = Program.StraightLift();
            m.SetTower(202, false);
            m.SetLow(102, 1f);
            r = Only(m, W);
            Check(r.LowFrom == 1 && r.LowTo == 2, W, $"past a missing tower: 1 / 2 (the next numbered tower), got {r.LowFrom} / {r.LowTo}");
            // The row's signature moves with the figure (the hub refreshes).
            Program.World a = Program.StraightLift();
            a.Build();
            int rev = a.Census.Revision;
            a.SetLow(103, 2f);
            a.Build();
            Check(a.Census.Revision != rev, W, "a span going under the floor does not bump Revision");
        }

        private static void Bt9Revision()
        {
            const string W = "bend/BT-9 revision";
            Program.World w = Program.StraightLift();
            w.Build();
            int rev = w.Census.Revision;
            w.Build();
            Check(w.Census.Revision == rev, W, "same line: same revision");
            float3 a = w.Tip(1), b = w.Tip(2);
            w.Node(203, math.lerp(a, b, 0.6f) + new float3(10f, 8f, 0f));
            w.Build();
            Check(w.Census.Revision != rev, W, "a moved tower bumps the revision, so the hub rebuilds its rows");
            Check(w.Census.Rows.Count == 1 && LiftCensus.BendWarnTenths(w.Census.Rows[0].BendDeg) > 0, W, "and the new bend warns");
        }

        private static void Bt10ToolJoint()
        {
            const string W = "bend/BT-10 tool joint";
            float3 far = new float3(0f, 0f, 0f), joint = new float3(0f, 10f, 100f);
            Check(LiftLineInput.JoinBendWarnDeg(far, joint, new float3(0f, 30f, 300f)) == 0f, W, "straight on: none");
            float3 turn10 = joint + 200f * new float3(math.sin(math.radians(10f)), 0f, math.cos(math.radians(10f)));
            float got = LiftLineInput.JoinBendWarnDeg(far, joint, turn10);
            Check(math.abs(got - 10f) < 1e-2f, W, $"a 10 deg turn reads 10, got {got:F3}");
            float3 turn4 = joint + 200f * new float3(math.sin(math.radians(4f)), 0f, math.cos(math.radians(4f)));
            Check(LiftLineInput.JoinBendWarnDeg(far, joint, turn4) == 0f, W, "4 deg: no warning");
            Check(LiftLineInput.JoinBendWarnDeg(far, joint, joint) == 0f, W, "a zero-length leg: none");
        }
    }
}
