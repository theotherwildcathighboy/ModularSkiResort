// Tests for one lift as an order (LiftOrder, LiftActRules, LiftLivePace). Where-tags `lift-act/...`, LA-1..LA-9. Pinned:
// - the price: line and stations, less a station that stands, never below 0, the same sum the planner writes
// - the station of an open end: the opposite of the other end's station, else the lower end is the base, in either click order
// - the stations of a drawn line stand with their stubs on its two ends, for every lift type and direction
// - a failed build in one act leaves nothing it placed, and never takes a station that stood before
// - the pace of the line under the cursor: a still mouse plans nothing, a slow plan never takes more than its share
// - the queue plans a drawn line between the same ends. The ghost leaves out the spans beside stations that are not built, and only those
// - every reason key of the queue gives the player a sentence about the right part, and the player's towers survive a second drawing

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LiftActTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            foreach (LiftTypeDef type in SkiCatalog.Lifts)
            {
                string w = "lift-act/" + type.Id;
                var order = new LiftOrder("T", type, new float2(0f, 0f), new float2(300f, 400f), LiftActRules.Cost(type, 500f, true, true));
                check(order.Known, w, "LA-1 the type has both station rows");
                long line = LiftActRules.Cost(type, 500f, false, false);
                check(line == (long)Math.Round(type.LinePerKm * 0.5), w, "LA-1 half a kilometer costs half the price per km: " + line);
                check(order.StillToPay(true, true) == line, w, "LA-1 two stations that stand leave the line's price");
                check(order.StillToPay(false, true) == line + type.StationCostBase, w, "LA-1 a top that stands leaves the base and the line");
                check(order.StillToPay(false, false) == order.Cost, w, "LA-1 nothing stands: the whole price");
                check(new LiftOrder("T", type, 0f, 1f, 5).StillToPay(true, true) == 0, w, "LA-1 never below 0");

                // LA-3: the stubs stand on the drawn ends
                for (int k = 0; k < 16; k++)
                {
                    float ang = k * math.PI / 8f + 0.13f;
                    float2 a = new float2(-812.5f, 431.25f), b = a + new float2(math.cos(ang), math.sin(ang)) * (90f + 60f * k);
                    StationAlign.LiftPose p = LiftActRules.PoseFromTips(a, b, order.BaseDef, order.TopDef);
                    bool on = p.Valid && math.distance(p.BaseTip.xz, a) < 0.01f && math.distance(p.TopTip.xz, b) < 0.01f;
                    check(on, w, $"LA-3 direction {k}: the stubs stand on the line's ends (off {math.distance(p.BaseTip.xz, a):F3} / {math.distance(p.TopTip.xz, b):F3} m)");
                    check(math.abs(p.TipDistanceM - math.distance(a, b)) < 0.01f, w, $"LA-3 direction {k}: the line keeps its length");
                    check(!StationAlign.LineLeavesBackward(StationAlign.Axis(p.BaseRotation), a, b) &&
                          !StationAlign.LineLeavesBackward(StationAlign.Axis(p.TopRotation), b, a), w, $"LA-3 direction {k}: both stations face the line");
                }
                check(!LiftActRules.PoseFromTips(1f, 1f, order.BaseDef, order.TopDef).Valid, w, "LA-3 one point is no line");
                DrawnLine(check, type, w);
            }
            Parts(check);
            check(LiftActRules.Cost(null, 100f, true, true) == -1 && LiftActRules.Cost(SkiCatalog.Lifts[0], float.NaN, true, true) == -1, "lift-act",
                  "LA-1 no type or no length: no price");
            check(!new LiftOrder("T", null, 0f, 1f, 5).Known, "lift-act", "LA-1 no type: not known");

            // LA-2
            const string r = "lift-act/role";
            check(LiftActRules.RoleOfGroundEnd(StationRole.Base, 5f, 900f, true) == StationRole.Top, r, "LA-2 a base at the other end: a top, also below it");
            check(LiftActRules.RoleOfGroundEnd(StationRole.Top, 900f, 5f, false) == StationRole.Base, r, "LA-2 a top at the other end: a base, also above it");
            foreach (float2 y in new[] { new float2(10f, 90f), new float2(90f, 10f), new float2(50f, 50f) })
                check(LiftActRules.RoleOfGroundEnd(null, y.x, y.y, true) != LiftActRules.RoleOfGroundEnd(null, y.y, y.x, false), r,
                      $"LA-2 heights {y.x} / {y.y}: one base and one top");
            check(LiftActRules.RoleOfGroundEnd(null, 10f, 90f, false) == StationRole.Base, r, "LA-2 the lower end is the base, clicked second");

            // LA-4: every case of what stood before and what failed
            for (int m = 0; m < 16; m++)
            {
                bool all = (m & 1) != 0, built = (m & 2) != 0, b = (m & 4) != 0, t = (m & 8) != 0;
                LiftActRules.Leftovers(all, built, b, t, out bool rb, out bool rt);
                check((!rb || b) && (!rt || t), "lift-act/leftovers", $"LA-4 case {m}: only what the build placed goes");
                check(!built || (!rb && !rt), "lift-act/leftovers", $"LA-4 case {m}: a built lift keeps its stations");
                check(!all || built || (rb == b && rt == t), "lift-act/leftovers", $"LA-4 case {m}: all or nothing leaves no station behind");
                check(all || (!rb && !rt), "lift-act/leftovers", $"LA-4 case {m}: the planner's lift keeps its base");
            }

            // LA-5: the pace, case by case
            const string pw = "lift-act/pace";
            float inf = float.PositiveInfinity;
            check(LiftLivePace.PlanNow(inf, 10f, 0f, 0f), pw, "LA-5 a new end plans at once");
            check(!LiftLivePace.PlanNow(0f, 10f, 0f, 10f), pw, "LA-5 a still mouse plans nothing");
            check(!LiftLivePace.PlanNow(3f, 10f, 0f, 0f), pw, "LA-5 a short move waits for the rest");
            check(LiftLivePace.PlanNow(3f, 10f, 0f, 1f), pw, "LA-5 the rest after a short move plans once more");
            check(!LiftLivePace.PlanNow(50f, 0.1f, 0f, 0f), pw, "LA-5 at most five plans a second");
            check(!LiftLivePace.PlanNow(50f, 0.5f, 0.1f, 0f) && LiftLivePace.PlanNow(50f, 0.81f, 0.1f, 0f), pw, "LA-5 a slow plan waits eight times as long");
            check(!LiftLivePace.PlanNow(float.NaN, 10f, 0f, 10f), pw, "LA-5 a bad number plans nothing");
            check(LiftLivePace.PreviewNow(0f, 1f) && !LiftLivePace.PreviewNow(0f, 0.1f) && !LiftLivePace.PreviewNow(5f, 1f), pw, "LA-5 the game's preview stands only at rest");

            // LA-6: a mouse that travels 10 s at 60 frames a second, then rests: the plan ends on the cursor, the share holds
            foreach (float cost in new[] { 0.002f, 0.03f, 0.2f })
            {
                float t = 0f, planAt = -10f, plannedX = inf, x = 0f, movedAt = 0f, busy = 0f;
                int plans = 0;
                for (int f = 0; f < 60 * 15; f++)
                {
                    t += 1f / 60f;
                    if (t < 10f) { x += 1.5f; movedAt = t; }
                    float moved = float.IsPositiveInfinity(plannedX) ? inf : math.abs(x - plannedX);
                    if (LiftLivePace.PlanNow(moved, t - planAt, plans == 0 ? 0f : cost, t - movedAt)) { plannedX = x; planAt = t; plans++; busy += cost; }
                }
                check(plannedX == x, pw, $"LA-6 a plan of {cost * 1000f:F0} ms: the last plan is the cursor's spot");
                check(plans > 5 && busy <= 15f / LiftLivePace.PlanShare + cost, pw, $"LA-6 a plan of {cost * 1000f:F0} ms: {plans} plans took {busy:F2} s of 15 s");
            }
        }

        // LA-7: a drawn line and the order the queue gets are one lift, on ground that rises, tilts and rolls
        private static void DrawnLine(Func<bool, string, string, bool> check, LiftTypeDef type, string w)
        {
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For(type.Id);
            float Ground(float3 p) => 600f + 0.18f * p.z + 0.02f * p.x + 2f * math.sin(p.z * 0.02f);
            foreach (float2 b in new[] { new float2(-1000f, 1700f), new float2(312.5f, -80f) })
            {
                float2 t = b + new float2(36f, 420f);
                LiftOrder order = LiftOrder.FromTips("T", type, b, t, 1);
                StationAlign.LiftPose drawn = LiftActRules.PoseFromTips(b, t, order.BaseDef, order.TopDef), queued = order.Pose();
                check(drawn.Valid && queued.Valid && math.distance(drawn.BasePosition.xz, queued.BasePosition.xz) == 0f && math.distance(drawn.TopPosition.xz, queued.TopPosition.xz) == 0f,
                      w, "LA-7 the queue places the stations where the tool showed them");
                LiftTowerPlan plan = LiftLineInput.PlanQueueLine(c, order.BaseDef, order.TopDef, order.Bottom, order.Top, Ground, null,
                                                                 out StationAlign.QueueStation bottom, out StationAlign.QueueStation top, out LiftLineEdit edit);
                check(plan != null && math.distance(bottom.Tip.xz, b) < 0.01f && math.distance(top.Tip.xz, t) < 0.01f, w, "LA-7 the queue's line runs between the clicked spots");
                if (plan == null)
                    continue;
                check(plan.Spans.Length >= 2, w, "LA-7 the line has a tower");

                // LA-9: the player's towers on a second drawing of the same line, and one step back
                float at = plan.Nodes[1].AlongM;
                check(!edit.TakeEdits(null) && !edit.TakeEdits(edit.Edits) && edit.UndoDepth == 0, w, "LA-9 no edits: nothing to take");
                check(edit.AddPin(at) == LiftLineEditResult.Done, w, "LA-9 the first tower can be pinned at " + at);
                LiftLineInput.PlanQueueLine(c, order.BaseDef, order.TopDef, order.Bottom, order.Top, Ground, null, out _, out _, out LiftLineEdit again);
                check(again.TakeEdits(edit.Edits) && again.Pins.Count == 1 && again.Pins[0] == edit.Pins[0], w, "LA-9 the second drawing has the player's tower");
                check(again.Undo() && again.Pins.Count == 0 && again.UndoDepth == 0, w, "LA-9 one step back takes it off");
            }
        }

        private static void Parts(Func<bool, string, string, bool> check)
        {
            // LA-8: the ghost
            const string g = "lift-act/ghost";
            for (int spans = 1; spans <= 6; spans++)
                for (int m = 0; m < 4; m++)
                {
                    bool a = (m & 1) != 0, b = (m & 2) != 0;
                    int left = 0;
                    for (int i = 0; i < spans; i++)
                    {
                        bool gone = LiftActRules.GhostLeavesOut(i, spans, a, b);
                        left += gone ? 1 : 0;
                        check(!gone || (i == 0 && a) || (i == spans - 1 && b), g, $"LA-8 span {i} of {spans} beside no coming station stays");
                    }
                    check(left == Math.Min(spans, (a ? 1 : 0) + (b ? 1 : 0)), g, $"LA-8 {spans} span(s), case {m}: {left} left out");
                }

            // LA-8: the queue's keys (ResortLiftBuildSystem.Queue.cs, Act.cs)
            const string k = "lift-act/reason";
            foreach ((string key, ActReason want, string error) in new[]
            {
                ("BASE[OverlapExisting]", ActReason.Base, "OverlapExisting"), ("TOP[InWater]", ActReason.Top, "InWater"), ("TOP[GONE]", ActReason.Other, "GONE"),
                ("BASE[GONE]", ActReason.Other, "GONE"), ("GONE", ActReason.Other, null), ("MONEY", ActReason.Money, null), ("POSE", ActReason.Other, null),
                ("PREFAB", ActReason.Other, null), ("LINE[WAITING]", ActReason.Other, "WAITING"), ("LINE[OPEN]", ActReason.Other, "OPEN"), ("[", ActReason.Other, null),
                ("", ActReason.Other, null), (null, ActReason.Other, null),
            })
                check(LiftActRules.ReasonOf(key, out string got) == want && got == error, k, $"LA-8 '{key}': {want}, error {got ?? "none"}");
        }
    }
}
