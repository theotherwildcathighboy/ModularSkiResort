// r61 (field r59, "Highland Express", detachable): the planner, the fit and the problem check judge a span on one rope model.
// The field pair, same span (p6 -> p7, 124 m xz, the top station at p7):
//   fit / planner: "lowest carrier above ground min +3.3 at 90 m (floor margin +0.3) -> clear", ropes 828.65 / 863.24
//   check (LiftClearanceSystem, the real HV lane): "2.27 m above the ground: rope y 850.33 (lane ends 828.65 / 863.24), ground 844.76,
//   90 m from the start node, 34 m from the end node, -2.6 m off the node chord"
// Where-tags `lanefit/LF-n`. The check side here is the engine's lane rebuilt from the decompile (LaneSystem.CreateEdgeLane,
// Game.Net/LaneSystem.cs:4185-4193 in 1.7.0f1: b / c = lerp(a, d, 1/3, 2/3), y -= xz length x m_Hanging x 4/3) and sampled as
// LiftClearanceSystem.MeasureEdge samples it (n = ceil(lane length / StepM), the station skip, the carrier drop, LowSpan).

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    internal static class LaneFitTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static readonly List<string> s_Report = new List<string>();

        public static IReadOnlyList<string> Report => s_Report;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        // The field span (Mod-lift4.log 18:05:16): p6 a DQ12 tower (rope 828.65), p7 the top station (rope lane anchor 863.24), 124 m xz.
        private const float SpanM = 124f, RopeP6 = 828.65f, RopeP7 = 863.24f, LowAtM = 90f;
        // SkiDQTopStationBuilding (gamedata-mirror): the HV rope sub-lanes start at local z -12.125, the stub tip node is at z -16. The
        // line's lane anchors there (LaneSystem.FindAnchor), 3.875 m past the end node, inside the station.
        private const float DqTopRunM = 3.875f;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            s_Report.Clear();
            Lf1FieldSpan();
            Lf1bFreePlan();
            Lf2CrossSlope();
            Lf3AnchorRun();
            Lf4Cost();
            Lf5QueueLine();
        }

        private static string F(float v, string f = "F2") => v.ToString(f, CultureInfo.InvariantCulture);

        /// <summary>The field ground: flat across, along the line it sits so that the planner's chord model (the rope hung from the
        /// two end nodes) has its lowest carrier +3.3 m over it at 90 m, as logged, and more everywhere else (0.1 m per meter).</summary>
        private static float FieldGround(float along, float lateral, float crossSlope)
        {
            float3 a = new float3(0f, RopeP6, 0f), d = new float3(SpanM, RopeP7, 0f);
            float chordRope = LiftTowerEdit.HangingY(a, d, Dq.SagRatio, along / SpanM);
            return chordRope - Dq.CarrierDropM - (Dq.FloorM + 0.3f + 0.1f * math.abs(along - LowAtM)) - crossSlope * lateral;
        }

        private static LiftTowerPlanConstants Dq => LiftTowerPlanConstants.For("detachable");

        /// <summary>The lowest carrier over the ground on the engine's rope lane of a span, as LiftClearanceSystem.MeasureEdge measures it.
        /// The lane runs <paramref name="lateral"/> off the node chord from (<paramref name="sa"/>, <paramref name="ya"/>) to
        /// (<paramref name="sb"/>, <paramref name="yb"/>) (meters along the line; the anchors LaneSystem joined it to). Samples within
        /// StationClearM of a station end node are skipped.</summary>
        internal static float CheckLane(LiftTowerPlanConstants c, LiftTerrainSampler ground, float sa, float ya, float sb, float yb, float lateral,
                                        float nodeA, bool stationA, float nodeB, bool stationB, out float atM, out float ropeAt, out float groundAt)
        {
            float3 a = new float3(sa, ya, lateral), d = new float3(sb, yb, lateral);
            LiftTowerEdit.HangingCurve(a, d, c.SagRatio, out float3 b, out float3 cc);
            // curve.m_Length: the 3D arc length of the bezier
            float len = 0f;
            float3 prev = a;
            for (int i = 1; i <= 256; i++)
            {
                float t = i / 256f, u = 1f - t;
                float3 p = u * u * u * a + 3f * u * u * t * b + 3f * u * t * t * cc + t * t * t * d;
                len += math.distance(prev, p);
                prev = p;
            }
            int n = math.clamp((int)math.ceil(len / c.StepM), 4, LiftClearanceMaxSamples);
            float worst = float.MaxValue;
            atM = ropeAt = groundAt = float.NaN;
            for (int q = 0; q <= n; q++)
            {
                float t = q / (float)n, u = 1f - t;
                float3 p = u * u * u * a + 3f * u * u * t * b + 3f * u * t * t * cc + t * t * t * d;
                if ((stationA && math.length(new float2(p.x - nodeA, p.z)) < c.StationClearM) ||
                    (stationB && math.length(new float2(p.x - nodeB, p.z)) < c.StationClearM))
                    continue;
                float g = ground(p.x, p.z);
                float clear = p.y - c.CarrierDropM - g;
                if (clear < worst)
                {
                    worst = clear;
                    atM = p.x;
                    ropeAt = p.y;
                    groundAt = g;
                }
            }
            return worst;
        }

        private const int LiftClearanceMaxSamples = 400;   // LiftClearanceSystem.MaxSamples

        /// <summary>The planner's verdict on the field span as the fit judges it (PlanFixed, the line as it stands: no inner node, end A
        /// a tower, end B the top station).</summary>
        private static LiftTowerPlan FitSpan(LiftTerrainSampler ground, float runB)
        {
            var p = new LiftTowerPlanner { StationA = false, StationB = true, EndAnchorRunB = runB };
            return p.PlanFixed(ground, SpanM, RopeP6, RopeP7, Dq, new float[0], new int[0], null, assign: false);
        }

        /// <summary>LF-1: the field span. Before r61 the planner hung the rope from the station's stub node; the engine hangs it from the
        /// station's rope anchor 3.875 m further on (a 127.9 m lane: more sag, and the high end farther away). The check measured that
        /// lane 0.96 m lower at 90 m than the planner's model. The planner said clear (+3.3) where the check said low (2.27 field, 2.34
        /// here on flat ground).</summary>
        private static void Lf1FieldSpan()
        {
            const string W = "lanefit/LF-1 field span";
            LiftTowerPlanConstants c = Dq;
            LiftTerrainSampler ground = (s, l) => FieldGround(s, l, 0f);
            // Before r61 (the rope hung from the stub node): the field's verdict, +3.3 m at 90 m, clear.
            LiftPlanSpan old = FitSpan(ground, 0f).Spans[0];
            s_Report.Add("LF-1 before (anchor at the node): lowest carrier " + F(old.MinChairAboveGroundM) + " m at " + F(old.MinFloorMarginAtM, "F1") +
                         " m (margin " + F(old.MinFloorMarginM) + ", " + (old.FloorViolated ? "FLOOR VIOLATED" : "clear") + ")");
            Check(math.abs(old.MinChairAboveGroundM - 3.3f) < 0.05f && math.abs(old.MinFloorMarginAtM - LowAtM) < 0.5f && !old.FloorViolated, W,
                  "the node-hung model reproduces the field verdict +3.3 m at 90 m, clear; got " + F(old.MinChairAboveGroundM) + " at " + F(old.MinFloorMarginAtM, "F1"));
            LiftTowerPlan plan = FitSpan(ground, DqTopRunM);
            LiftPlanSpan sp = plan.Spans[0];
            Check(math.abs(plan.Nodes[1].AnchorAlongM - (SpanM + DqTopRunM)) < 1e-3f, W, "the station end's span hangs from its anchor 3.875 m past the node; got " +
                  F(plan.Nodes[1].AnchorAlongM - SpanM, "F3"));
            Check(math.abs(plan.RopeAt(0, LowAtM) - 850.33f) < 0.05f, W, "LiftTowerPlan.RopeAt at 90 m reads the logged lane rope y 850.33; got " + F(plan.RopeAt(0, LowAtM)));
            float worst = float.MaxValue;
            float wAt = 0f, wRope = 0f, wGround = 0f;
            float gauge = SkiCatalog.LiftById("detachable").GaugeHalfM;   // the rope lanes at x ±2.6 (SkiDetachableHV)
            foreach (float lat in new[] { -gauge, gauge })
            {
                float g = CheckLane(c, ground, 0f, RopeP6, SpanM + DqTopRunM, RopeP7, lat, 0f, false, SpanM, true,
                                    out float at, out float rope, out float gr);
                if (g < worst)
                {
                    worst = g;
                    wAt = at;
                    wRope = rope;
                    wGround = gr;
                }
            }
            bool planClear = !sp.FloorViolated;
            bool checkLow = LiftTowerPlanner.LowSpan(worst, c.FloorM);
            s_Report.Add("LF-1 after (anchor 3.875 m past the node): planner lowest carrier " + F(sp.MinChairAboveGroundM) + " m at " + F(sp.MinFloorMarginAtM, "F1") + " m (margin " +
                         F(sp.MinFloorMarginM) + ", " + (planClear ? "clear" : "FLOOR VIOLATED") + "); check: " + F(worst) + " m at " + F(wAt, "F1") +
                         " m, rope y " + F(wRope) + ", ground " + F(wGround) + " (" + (checkLow ? "low" : "not low") + ")");
            Check(math.abs(wRope - 850.33f) < 0.05f, W, "the engine lane reproduces the logged rope y 850.33 at 90 m; got " + F(wRope) + " at " + F(wAt, "F1"));
            Check(!(planClear && checkLow), W, "a span the planner calls clear is one the check does not call low (planner " +
                  F(sp.MinChairAboveGroundM) + " m, check " + F(worst) + " m)");
            Check(math.abs(sp.MinChairAboveGroundM - worst) <= 0.1f, W, "the planner's lowest carrier is the check's within 0.1 m (planner " +
                  F(sp.MinChairAboveGroundM) + ", check " + F(worst) + ")");
        }

        /// <summary>LF-1b: the lift tool's free plan of the field section with the anchor: the planner sees the span short and plans what it
        /// plans for any low span (a tower or a taller member). The check on the planned line's lanes then agrees: not low.</summary>
        private static void Lf1bFreePlan()
        {
            const string W = "lanefit/LF-1b free plan";
            LiftTowerPlanConstants c = Dq;
            LiftTerrainSampler ground = (s, l) => FieldGround(s, l, 0f);
            float gauge = SkiCatalog.LiftById("detachable").GaugeHalfM;
            foreach (float run in new[] { 0f, DqTopRunM })
            {
                var p = new LiftTowerPlanner { StationA = false, StationB = true, EndAnchorRunB = run, EndNodeYA = RopeP6 - 10.27f, EndNodeYB = RopeP7 - 10.27f };
                LiftTowerPlan plan = p.Plan(ground, SpanM, RopeP6, RopeP7, c);
                float checkWorst = float.MaxValue, planWorst = float.MaxValue;
                for (int s = 0; s < plan.Spans.Length; s++)
                {
                    LiftPlanNode a = plan.Nodes[s], b = plan.Nodes[s + 1];
                    // the engine's lane: a tower's anchor as planned (its lean); the station's from the prefab (DqTopRunM), whatever the planner assumed
                    float sb = s + 1 == plan.Spans.Length ? SpanM + DqTopRunM : b.AnchorAlongM;
                    foreach (float lat in new[] { -gauge, gauge })
                        checkWorst = math.min(checkWorst, CheckLane(c, ground, a.AnchorAlongM, a.AnchorRopeM, sb, b.AnchorRopeM, lat, a.AlongM, false,
                                                                    b.AlongM, b.IsStation && s + 1 == plan.Spans.Length, out _, out _, out _));
                    planWorst = math.min(planWorst, plan.Spans[s].MinChairAboveGroundM);
                }
                bool planClear = plan.Clear, checkLow = LiftTowerPlanner.LowSpan(checkWorst, c.FloorM);
                s_Report.Add("LF-1b run " + F(run, "F3") + ": " + plan.LineTowers + " line tower(s) {" + plan.MemberCounts() + "}, planner lowest carrier " +
                             F(planWorst) + " (" + (planClear ? "clear" : "NOT CLEAR") + "), check " + F(checkWorst) + " (" + (checkLow ? "low" : "not low") + ")");
                if (run > 0f)
                {
                    Check(planClear && !checkLow, W, "with the anchor the planned line is clear and the check agrees (planner " + F(planWorst) + ", check " + F(checkWorst) + ")");
                    Check(planWorst <= checkWorst + 0.1f, W, "the planner is never more than 0.1 m above the check (planner " + F(planWorst) + ", check " + F(checkWorst) + ")");
                }
            }
        }

        /// <summary>LF-3: the anchor run. LiftLineInput.AnchorRunM (the fit on the built lane's end, the tool on a station's sub-lane
        /// anchor) and the catalog rows (StationDef.RopeAnchorRunM, a ground end's coming station; EI-48 gates the z against the mirror).</summary>
        private static void Lf3AnchorRun()
        {
            const string W = "lanefit/LF-3 anchor run";
            // the field's top end: the line comes from (0, -124) to the stub node (0, 0); the lane anchor 3.875 m further, 2.6 m aside
            Check(math.abs(LiftLineInput.AnchorRunM(new float2(-2.6f, 3.875f), new float2(0f, 0f), new float2(0f, -SpanM)) - 3.875f) < 1e-4f, W,
                  "an anchor past the node reads +3.875 (the lateral 2.6 m does not count)");
            Check(math.abs(LiftLineInput.AnchorRunM(new float2(1f, -2f), new float2(0f, 0f), new float2(0f, -SpanM)) + 2f) < 1e-4f, W,
                  "an anchor inside the span reads negative");
            Check(LiftLineInput.AnchorRunM(new float2(5f, 5f), new float2(1f, 1f), new float2(1f, 1f)) == 0f &&
                  LiftLineInput.AnchorRunM(new float2(float.NaN), new float2(0f, 0f), new float2(0f, -1f)) == 0f, W, "a point line or no anchor reads 0");
            StationDef dqTop = SkiCatalog.StationOf(SkiCatalog.LiftById("detachable").Index, StationRole.Top);
            Check(dqTop != null && math.abs(dqTop.RopeAnchorRunM - DqTopRunM) < 1e-4f, W, "the DQ top station's catalog run is the field's 3.875 m; got " +
                  (dqTop == null ? "no row" : F(dqTop.RopeAnchorRunM, "F3")));
            foreach (LiftTypeDef def in SkiCatalog.Lifts)
                foreach (StationRole role in new[] { StationRole.Base, StationRole.Top })
                {
                    StationDef st = SkiCatalog.StationOf(def.Index, role);
                    if (st == null)
                        continue;
                    s_Report.Add("LF-3 " + st.Prefab + ": rope anchor " + F(st.RopeAnchorRunM, "F3") + " m past the stub tip");
                    Check(st.RopeAnchorRunM >= 0f && st.RopeAnchorRunM < 10f, W, st.Prefab + ": the anchor lies 0..10 m into the station; got " + F(st.RopeAnchorRunM, "F3"));
                }
        }

        /// <summary>LF-4: cost. The anchor adds no terrain sample and no search state (one branch per span end): the planner's time on a
        /// 1,152 m line with and without the run, reported (not gated: timing noise).</summary>
        private static void Lf4Cost()
        {
            LiftTowerPlanConstants c = Dq;
            LiftTerrainSampler ground = (s, l) => 534f + 0.28f * s + 6f * math.sin(s / 37f) + 0.2f * l;
            double[] ms = new double[2];
            for (int pass = 0; pass < 2; pass++)
                for (int v = 0; v < 2; v++)
                {
                    var p = new LiftTowerPlanner { StationA = true, StationB = true, EndAnchorRunA = v * 4.875f, EndAnchorRunB = v * 3.875f };
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    for (int r = 0; r < 20; r++)
                        p.Plan(ground, 1152f, 537.77f, 863.24f, c);
                    if (pass == 1)
                        ms[v] = sw.Elapsed.TotalMilliseconds / 20.0;
                }
            s_Report.Add("LF-4 cost, 1,152 m DQ line, mean of 20 plans: anchors at the nodes " + F((float)ms[0], "F2") + " ms, anchors past them " +
                         F((float)ms[1], "F2") + " ms");
        }

        /// <summary>The lowest carrier over the ground on the built lanes of a whole plan (CheckLane on each span, both rope lanes): a
        /// tower's anchor as planned, a station end's from its catalog row (the coming station's RopeAnchorRunM), whatever the planner
        /// assumed. <paramref name="span"/> = the worst span.</summary>
        private static float CheckPlan(LiftTowerPlan plan, LiftTowerPlanConstants c, LiftTerrainSampler ground, float lengthM, float runA, float runB,
                                       float gauge, out int span)
        {
            float worst = float.MaxValue;
            span = -1;
            int last = plan.Nodes.Length - 1;
            for (int s = 0; s < last; s++)
            {
                LiftPlanNode a = plan.Nodes[s], b = plan.Nodes[s + 1];
                float sa = s == 0 ? -runA : a.AnchorAlongM, sb = s + 1 == last ? lengthM + runB : b.AnchorAlongM;
                foreach (float lat in new[] { -gauge, gauge })
                {
                    float g = CheckLane(c, ground, sa, a.AnchorRopeM, sb, b.AnchorRopeM, lat, 0f, true, lengthM, true, out _, out _, out _);
                    if (g < worst)
                    {
                        worst = g;
                        span = s;
                    }
                }
            }
            return worst;
        }

        // LF-5 terrain: a straight fixed-grip line up a 20 % slope that eases to 12 % for its last 100 m below the top station (the top end
        // span hangs over the convex break), a 2 % cross slope.
        private const float Lf5LengthM = 520f, Lf5G1 = 0.20f, Lf5G2 = 0.12f, Lf5BreakM = 100f;

        private static float Lf5Ground(float3 p)
        {
            float z = p.z;
            float y = 1000f + Lf5G1 * math.min(z, Lf5LengthM - Lf5BreakM) + Lf5G2 * math.max(0f, z - (Lf5LengthM - Lf5BreakM));
            return y + 0.02f * p.x;
        }

        /// <summary>LF-5 (r72): a line the ski-area planner queues (LiftLineInput.PlanQueueLine, both stations not built yet). The queue
        /// plans its end spans from the coming stations' rope anchors (the catalog rows, as the lift tool plans a ground end), so the
        /// planned line is clear and the check on its built lanes agrees. The same line with the anchors at the stub tips (run 0, the
        /// queue before r72) was called clear by the planner while the check finds its top end span low: the Highland Lift 4 bug.</summary>
        private static void Lf5QueueLine()
        {
            const string W = "lanefit/LF-5 queue line";
            LiftTypeDef def = SkiCatalog.LiftById("fixedGrip");
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For(def);
            StationDef sb = SkiCatalog.StationOf(def.Index, StationRole.Base), st = SkiCatalog.StationOf(def.Index, StationRole.Top);
            LiftTowerPlan plan = LiftLineInput.PlanQueueLine(c, sb, st, new float2(0f, 0f), new float2(0f, Lf5LengthM), Lf5Ground, new LiftTowerPlanner(),
                out StationAlign.QueueStation qb, out StationAlign.QueueStation qt, out LiftLineEdit e);
            if (!Check(plan != null && e != null, W, "the queue plans the line"))
                return;
            float runA = sb.RopeAnchorRunM, runB = st.RopeAnchorRunM;
            Check(runA > 0f && runB > 0f && e.AnchorRunA == runA && e.AnchorRunB == runB, W, "the queue line hangs both end spans from the coming stations' anchors (" +
                  F(e.AnchorRunA, "F3") + " / " + F(e.AnchorRunB, "F3") + ", catalog " + F(runA, "F3") + " / " + F(runB, "F3") + ")");
            Check(math.abs(plan.Nodes[0].AnchorAlongM + runA) < 1e-3f && math.abs(plan.Nodes[plan.Nodes.Length - 1].AnchorAlongM - (e.LengthM + runB)) < 1e-3f, W,
                  "the plan's end nodes hang from the anchors (" + F(plan.Nodes[0].AnchorAlongM, "F3") + " / " + F(plan.Nodes[plan.Nodes.Length - 1].AnchorAlongM - e.LengthM, "F3") + ")");
            // the queue's ground (PlanQueueLine's samplers: the line's points, the pads the placed stations leave)
            LiftTerrainSampler fromA = LiftLineInput.PadSampler((s, l) => Lf5Ground(e.PointAt(s, l)), e.LengthM, false, sb, qb.StationY, st, qt.StationY,
                LiftLineInput.PlacedPadReachM);
            LiftTerrainSampler fromB = LiftLineInput.PadSampler((s, l) => Lf5Ground(e.PointFromB(s, l)), e.LengthM, true, sb, qb.StationY, st, qt.StationY,
                LiftLineInput.PlacedPadReachM);
            float gauge = def.GaugeHalfM;
            float check = CheckPlan(plan, c, fromA, e.LengthM, runA, runB, gauge, out int cs);
            float planWorst = float.MaxValue;
            for (int s = 0; s < plan.Spans.Length; s++)
                planWorst = math.min(planWorst, plan.Spans[s].MinChairAboveGroundM);
            s_Report.Add("LF-5 queue line (anchors " + F(runA, "F3") + " / " + F(runB, "F3") + "): " + plan.LineTowers + " tower(s) {" + plan.MemberCounts() + "}, " +
                         (plan.Clear ? "clear" : "NOT CLEAR") + ", planner lowest carrier " + F(planWorst) + ", check " + F(check) + " (span " + (cs + 1) + " of " + plan.Spans.Length + ")");
            Check(plan.Clear && !LiftTowerPlanner.LowSpan(check, c.FloorM), W, "the queue line is clear and the check on its built lanes agrees (check " + F(check) + ")");
            Check(planWorst <= check + 0.1f, W, "the planner is never more than 0.1 m above the check (planner " + F(planWorst) + ", check " + F(check) + ")");
            // run 0: the same line with the end spans hung from the stub tips, as the queue planned it before r72
            e.AnchorRunA = e.AnchorRunB = 0f;
            LiftTowerPlan old = e.Replan(fromA, fromB);
            float oldCheck = CheckPlan(old, c, fromA, e.LengthM, runA, runB, gauge, out int os);
            int ends = old.Spans.Length - 1;
            s_Report.Add("LF-5 run 0 (before r72): " + old.LineTowers + " tower(s) {" + old.MemberCounts() + "}, " + (old.Clear ? "clear" : "NOT CLEAR") +
                         ", top end span planner " + F(old.Spans[ends].MinChairAboveGroundM) + " (margin " + F(old.Spans[ends].MinFloorMarginM) + "), check " + F(oldCheck) +
                         " (span " + (os + 1) + " of " + old.Spans.Length + ", " + (LiftTowerPlanner.LowSpan(oldCheck, c.FloorM) ? "low" : "not low") + ")");
            Check(old.Clear && LiftTowerPlanner.LowSpan(oldCheck, c.FloorM) && (os == 0 || os == ends), W,
                  "at run 0 the planner called the line clear and the check finds an end span low (the bug r72 fixes; check " + F(oldCheck) + " on span " + (os + 1) + ")");
        }

        /// <summary>LF-2: the cross-slope reading of the field pair (a ~1 m cross slope under the side lane). The planner judges the high
        /// side of the center and ±HalfWidthM; every type's rope lanes run inside that (GaugeHalfM). Over a planar cross slope the
        /// planner's ground is never under a lane's, so a cross slope alone cannot make the planner clear what the check finds low.</summary>
        private static void Lf2CrossSlope()
        {
            const string W = "lanefit/LF-2 cross slope";
            foreach (LiftTypeDef def in SkiCatalog.Lifts)
            {
                LiftTowerPlanConstants k = LiftTowerPlanConstants.For(def);
                if (k == null)
                    continue;
                Check(k.HalfWidthM >= def.GaugeHalfM, W, def.Id + ": the planner's sides ±" + F(k.HalfWidthM, "F1") +
                      " m enclose the rope lanes ±" + F(def.GaugeHalfM, "F1") + " m");
            }
            LiftTowerPlanConstants c = Dq;
            float slope = 1f / 2.6f;   // 1 m over 2.6 m, rising toward the left lane
            LiftTerrainSampler ground = (s, l) => FieldGround(s, l, slope);
            // the station anchor at the node (a run of 0): the ground alone differs
            var p = new LiftTowerPlanner { StationA = false, StationB = true };
            LiftTowerPlan plan = p.PlanFixed(ground, SpanM, RopeP6, RopeP7, c, new float[0], new int[0], null, assign: false);
            float left = CheckLane(c, ground, 0f, RopeP6, SpanM, RopeP7, -SkiCatalog.LiftById("detachable").GaugeHalfM, 0f, false, SpanM, true, out float at, out _, out _);
            s_Report.Add("LF-2 cross slope 1 m / 2.6 m: planner " + F(plan.Spans[0].MinChairAboveGroundM) + " m, check (left lane) " + F(left) + " m at " + F(at, "F1"));
            Check(plan.Spans[0].MinChairAboveGroundM <= left + 0.01f, W, "the planner's high side is never under the lane's ground (planner " +
                  F(plan.Spans[0].MinChairAboveGroundM) + ", check " + F(left) + ")");
        }
    }
}
