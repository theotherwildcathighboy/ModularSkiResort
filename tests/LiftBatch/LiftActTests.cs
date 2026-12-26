// Tests for one lift as an order (LiftOrder, LiftActRules, LiftLivePace). Where-tags `lift-act/...`, LA-1..LA-17. Pinned:
// - the price: line and stations, less a station that stands, never below 0, the same sum the planner writes
// - the station of an open end: the opposite of the other end's station, else the lower end is the base, in either click order
// - the stations of a drawn line stand with their stubs on its two ends. A failed build in one act takes only what it placed
// - the pace of the line under the cursor: a still mouse plans nothing, a slow plan never takes more than its share
// - the queue plans a drawn line between the same ends. The ghost leaves out the spans beside stations that are not built, and only those
// - the first station alone faces up the slope, turns the short way, and holds still for small changes
// - every reason key of the queue gives the player a sentence about the right part, and the player's towers survive a second drawing

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LiftActTests
    {
        /// <summary>LA-16: the longest lift of each type, on five kinds of ground: the second end stops where the built line has that length. LA-17: an
        /// older, longer lift, and a T-bar pulled out to 5 km.</summary>
        private static void Longest(Func<bool, string, string, bool> check)
        {
            const string w = "lift-act/longest";
            var grounds = new (string Name, Func<float, float> H)[]
            {
                ("flat", s => 500f),
                ("slope", s => 500f + 0.25f * s),
                ("steep", s => 500f + 0.42f * s),
                ("rolls", s => 500f + 0.2f * s + 60f * math.sin(s / 330f) + 5f * math.sin(s / 41f)),
                ("valley", s => 900f - 350f * math.sin(math.min(s, 2400f) / 2400f * math.PI)),
            };
            foreach (LiftTypeDef type in SkiCatalog.Lifts)
            {
                float max = LiftLengthRules.MaxM(type.Id);
                LiftTowerPlanConstants c = LiftTowerPlanConstants.For(type);
                check(max == (type.Id == "tbar" ? 1200f : type.Id == "fixedGrip" ? 3000f : type.Id == "detachable" ? 3500f : 6000f), w, $"LA-16 {type.Id}: the table ({max:F0} m)");
                foreach (var (name, h) in grounds)
                {
                    float[] ground = Enumerable.Range(0, 700).Select(i => h(i * LiftLengthRules.StepM)).ToArray();
                    float at = LiftLengthRules.FitM(ground, 9000f, c.MaxSpanM, max);
                    check(LiftLengthRules.LineM(ground, at, c.MaxSpanM) <= max && LiftLengthRules.LineM(ground, at + 3f, c.MaxSpanM) > max, w, $"LA-16 {type.Id} on {name}: the end is at the limit ({at:F0} m)");
                    check(LiftLengthRules.FitM(ground, at - 1f, c.MaxSpanM, max) == at - 1f, w, $"LA-16 {type.Id} on {name}: just under the limit nothing is cut");
                    check(math.abs(LiftLengthRules.FitM(ground, at + 3f, c.MaxSpanM, max) - at) < 1f, w, $"LA-16 {type.Id} on {name}: just over the limit the end stops at it");
                    LiftTowerPlan plan = LineOf(type, c, h, at, out _);
                    float built = plan != null ? LiftLineInput.BuiltLengthM(plan) : float.NaN;
                    check(built <= max && built > 0.97f * max, w, $"LA-16 {type.Id} on {name}: a lift at the limit is {built:F0} m of {max:F0} m");
                }
                for (uint seed = 30; seed <= 41; seed++)   // rough slopes: the number the hub shows (0.1 km or 0.1 mi) never passes the limit's
                {
                    var rng = new Unity.Mathematics.Random(seed * 7919u);
                    float grade = rng.NextFloat(-0.4f, 0.4f), wave = rng.NextFloat(0f, 90f), waveM = rng.NextFloat(150f, 700f), bump = rng.NextFloat(0f, 12f), bumpM = rng.NextFloat(20f, 80f);
                    Func<float, float> h = s => 3000f + grade * s + wave * math.sin(s / waveM) + bump * math.sin(s / bumpM);
                    float at = LiftLengthRules.FitM(Enumerable.Range(0, 700).Select(i => h(i * LiftLengthRules.StepM)).ToArray(), 9000f, c.MaxSpanM, max);
                    LiftTowerPlan plan = LineOf(type, c, h, at, out _);
                    float built = plan != null ? LiftLineInput.BuiltLengthM(plan) : float.NaN;
                    check(math.round(built / 100f) <= math.round(max / 100f) && math.round(built / 160.9344f) <= math.round(max / 160.9344f), w, $"LA-16 {type.Id} on rough slope {seed}: {built:F0} m shows more than {max:F0} m");
                }
                check(LiftLengthRules.RoomM(type.Id, 8000f, false) == 0f && LiftLengthRules.RoomM(type.Id, 8000f, true) == max, w, $"LA-17 {type.Id}: an older lift of 8 km gets no longer, but its gaps close");
                check(LiftLengthRules.RoomM(type.Id, 0.75f * max, false) == 0.25f * max, w, $"LA-17 {type.Id}: a line on a built one has what is left");
                check(LiftLengthRules.PlannedMaxM(type.Id) < max, w, $"LA-16 {type.Id}: the planner stays under the limit");
            }
            LiftTypeDef tbar = SkiCatalog.Lifts.First(l => l.Id == "tbar");
            Func<float, float> hill = s => 500f + 0.3f * s;
            float cut = LiftLengthRules.FitM(Enumerable.Range(0, 700).Select(i => hill(i * LiftLengthRules.StepM)).ToArray(), 5000f, TBarRules.SpanMaxM, LiftLengthRules.MaxM("tbar"));
            LiftTowerPlan pulled = LineOf(tbar, LiftTowerPlanConstants.For(tbar), hill, cut, out _);
            check(cut < 1200f && pulled != null && pulled.LengthM < 1200f && pulled.LineTowers < 40, w, $"LA-17 a T-bar pulled out to 5 km is planned at {cut:F0} m only");
        }

        private static LiftTowerPlan LineOf(LiftTypeDef type, LiftTowerPlanConstants c, Func<float, float> h, float lengthM, out LiftLineEdit edit) =>
            LiftLineInput.PlanQueueLine(c, SkiCatalog.StationOf(type.Index, StationRole.Base), SkiCatalog.StationOf(type.Index, StationRole.Top),
                                        LiftOrder.FromTips("test", type, 0f, new float2(lengthM, 0f), 0L).Bottom, LiftOrder.FromTips("test", type, 0f, new float2(lengthM, 0f), 0L).Top,
                                        p => h(p.x), null, out _, out _, out edit);

        /// <summary>LA-15: the first station alone.</summary>
        private static void Start(Func<bool, string, string, bool> check)
        {
            const string w = "lift-act/start";
            float Deg(float2 a, float2 b) => math.degrees(math.acos(math.clamp(math.dot(a, b), -1f, 1f)));
            var at = new float2(312f, -87f);
            for (int k = 0; k < 24; k++)
            {
                float ang = k * math.PI / 12f + 0.07f;
                var up = new float2(math.cos(ang), math.sin(ang));
                Func<float2, float> hill = p => 600f + 0.3f * math.dot(p, up) + 1.5f * math.sin(p.x * 0.4f) * math.cos(p.y * 0.3f);   // rolls of 1.5 m on it
                float2 found = LiftStartRules.Uphill(at, hill, float2.zero);
                check(math.abs(math.length(found) - 1f) < 1e-3f && Deg(found, up) < 8f, w, $"LA-15 slope {k}: the station faces up the slope (off {Deg(found, up):F1} deg)");
                var near = new float2(math.cos(ang + 0.1f), math.sin(ang + 0.1f));
                check(LiftStartRules.Uphill(at, hill, near).Equals(near), w, $"LA-15 slope {k}: a turn of 6 degrees is not made");
                float2 turned = -up;
                float before = 180f;
                int steps = 0;
                for (; steps < 100 && !turned.Equals(up); steps++)
                {
                    turned = LiftStartRules.Turn(turned, up, 4f);
                    float off = Deg(turned, up);
                    if (off > before + 0.05f || math.abs(math.length(turned) - 1f) > 1e-3f)
                        break;
                    before = off;
                }
                check(turned.Equals(up) && steps >= 44 && steps <= 46, w, $"LA-15 slope {k}: a half turn in steps of 4 degrees, never back ({steps} steps)");
            }
            var held = new float2(0f, 1f);
            check(LiftStartRules.Uphill(at, p => 500f + 0.01f * p.x, held).Equals(held) && LiftStartRules.Uphill(at, p => 500f, float2.zero).Equals(float2.zero), w,
                  "LA-15 flat ground keeps the facing, and gives none");
            check(LiftStartRules.Uphill(at, p => float.NaN, held).Equals(held), w, "LA-15 no ground: the facing stays");
            check(LiftStartRules.Turn(float2.zero, held, 1f).Equals(held), w, "LA-15 the first facing is taken at once");
            StationRole role = StationRole.Base;
            var seen = new List<StationRole>();
            foreach (float y in new[] { 100f, 99.5f, 98.9f, 99.5f, 100.2f, 99.5f })
                seen.Add(role = LiftStartRules.Role(role, 100f, y));
            check(string.Join(",", seen) == "Base,Base,Top,Top,Base,Base", w, "LA-15 the role follows the cursor's height and holds within a meter: " + string.Join(",", seen));
            foreach (LiftTypeDef type in SkiCatalog.Lifts)
            {
                StationDef b = SkiCatalog.StationOf(type.Index, StationRole.Base), t = SkiCatalog.StationOf(type.Index, StationRole.Top);
                StationAlign.LiftPose near = LiftActRules.PoseFromTips(at, at + LiftStartRules.PoseM * held, b, t), far = LiftActRules.PoseFromTips(at, at + 900f * held, b, t);
                check(near.Valid && math.distance(near.BasePosition.xz, far.BasePosition.xz) < 0.02f && math.distance(near.BaseTip.xz, at) < 0.01f, w,
                      $"LA-15 {type.Id}: the station alone stands where it stands with its line");
            }
        }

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
            LooseEnds(check);
            Guards(check);
            Errors(check);
            Price(check);
            Start(check);
            Longest(check);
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
            check(!LiftLivePace.PlanNow(50f, 0.09f, 0f, 0f), pw, "LA-5 at most ten plans a second");
            check(LiftLivePace.FollowNow(2f, 0.06f) && !LiftLivePace.FollowNow(2f, 0.04f) && !LiftLivePace.FollowNow(0.4f, 1f), pw, "LA-5 the stations follow a moving mouse 20 times a second at most");
            check(!LiftLivePace.PlanNow(50f, 0.5f, 0.1f, 0f) && LiftLivePace.PlanNow(50f, 0.81f, 0.1f, 0f), pw, "LA-5 a slow plan waits eight times as long");
            check(!LiftLivePace.PlanNow(float.NaN, 10f, 0f, 10f), pw, "LA-5 a bad number plans nothing");
            check(LiftLivePace.PreviewNow(0f, 1f) && !LiftLivePace.PreviewNow(0f, 0.1f) && !LiftLivePace.PreviewNow(5f, 1f), pw, "LA-5 the game's preview stands only at rest");

            check(LiftLivePace.DraftNow(0f) && LiftLivePace.DraftNow(0.14f) && !LiftLivePace.DraftNow(LiftLivePace.RestS), pw, "LA-5 a plan is a draft while the mouse travels, and exact at rest");
            check(LiftLivePace.PlanNow(0f, 10f, 0f, 1f, true) && !LiftLivePace.PlanNow(0f, 10f, 0f, 1f), pw, "LA-5 a draft is planned again at rest, an exact plan is not");
            check(!LiftLivePace.PlanNow(0f, 10f, 0f, 0.1f, true) && !LiftLivePace.PlanNow(float.NaN, 10f, 0f, 1f, true), pw, "LA-5 but not before the rest, and not for a bad number");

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
            // The same mouse with drafts, as the tool runs it: 1 s of travel, 1 s of rest, over and over. Each kind keeps its own pace.
            const float draftS = 0.02f, exactS = 0.15f;
            float now = 0f, at = 0f, lineAt = inf, draftAt = -10f, exactAt = -10f, stillAt = 0f;
            int drafts = 0, exacts = 0, wrong = 0;
            bool isDraft = false;
            for (int f = 0; f < 60 * 20; f++)
            {
                now += 1f / 60f;
                bool travels = (int)now % 2 == 0;
                if (travels) { at += 1.5f; stillAt = now; }
                float still = now - stillAt, gone = float.IsPositiveInfinity(lineAt) ? inf : math.abs(at - lineAt);
                bool draft = LiftLivePace.DraftNow(still);
                if (LiftLivePace.PlanNow(gone, now - (draft ? draftAt : exactAt), draft ? draftS : exactS, still, isDraft))
                {
                    lineAt = at;
                    draftAt = now;
                    if (draft) { drafts++; }
                    else { exacts++; exactAt = now; }
                    isDraft = draft;
                }
                if (!travels && still > 0.5f && (isDraft || lineAt != at))
                    wrong++;
            }
            check(exacts == 10, pw, $"LA-6 one exact plan per rest, no more: {exacts}");
            check(drafts >= 40, pw, $"LA-6 the drafts go on after an exact plan: {drafts}");
            check(wrong == 0, pw, $"LA-6 half a second into each rest the exact plan stands ({wrong} frames without)");
            // The mouse goes straight onto the hub: no ground under it any more, and the exact plan of its last spot still comes, once
            now = 0f; at = 0f; lineAt = inf; draftAt = exactAt = -10f; stillAt = 0f; isDraft = false;
            int onHub = 0;
            for (int f = 0; f < 60 * 3; f++)
            {
                now += 1f / 60f;
                bool ground = now < 1f;
                if (ground) { at += 1.5f; stillAt = now; }
                if (!LiftLivePace.LooksNow(ground, !float.IsPositiveInfinity(lineAt)))
                    continue;
                float still = now - stillAt, gone = float.IsPositiveInfinity(lineAt) ? inf : math.abs(at - lineAt);
                bool draft = LiftLivePace.DraftNow(still);
                if (!LiftLivePace.PlanNow(gone, now - (draft ? draftAt : exactAt), draft ? draftS : exactS, still, isDraft))
                    continue;
                lineAt = at;
                draftAt = now;
                exactAt = draft ? exactAt : now;
                onHub += ground || draft ? 0 : 1;
                isDraft = draft;
            }
            check(onHub == 1 && !isDraft && lineAt == at, pw, $"LA-6 the mouse on the hub: {onHub} exact plan(s), draft {isDraft}, {at - lineAt} m from the last spot");
            check(!LiftLivePace.LooksNow(false, false), pw, "LA-6 no line and no ground: nothing to plan");
            // While the mouse travels, nothing that stops the build is said of the plan
            foreach (var (key, shown) in new[] { ("PLAN_BAND", "PLAN_CLEAR"), ("PLAN_STEEP", "PLAN_CLEAR"), ("PLAN_LOW", "PLAN_LOW"), ("PLAN_CLEAR", "PLAN_CLEAR") })
                check(LiftLineInput.ShownPlanKey(key, true) == shown && LiftLineInput.ShownPlanKey(key, false) == key, pw, "LA-6 a draft with " + key + " shows " + shown);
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

        // LA-10: a line from a loose end goes to the other station of the built part, whatever the heights say
        private static void LooseEnds(Func<bool, string, string, bool> check)
        {
            const string r = "lift-act/loose";
            for (int towers = 0; towers < 5; towers++)
                foreach (StationRole there in new[] { StationRole.Base, StationRole.Top })
                    foreach (bool first in new[] { true, false })
                    {
                        int n = towers + 2;   // node 0 = the station's stub, node n - 1 = the loose end
                        StationRole? At(int node) => node == 0 ? there : (StationRole?)null;
                        LiftActRules.FarEnd(n - 1, Chain(n), At, out StationRole? role, out int far);
                        check(role == there && far == 0, r, $"LA-10 {towers} tower(s): the {there} at the far end is found");
                        // the crest case: the open ground lies lower than the loose tower, and the mirror case: higher
                        foreach (float open in new[] { 795f, 805f })
                            check(LiftActRules.RoleOfGroundEnd(role, open, 800f, first) != there, r, $"LA-10 {there} below or above, open end at {open}: never a second {there}");
                    }
            LiftActRules.FarEnd(4, Chain(5), n => null, out StationRole? none, out int end);
            check(none == null && end == 0, r, "LA-10 no station: the far end's node, for its height");
            LiftActRules.FarEnd(7, (n, into) => { }, n => StationRole.Base, out none, out end);
            check(none == null && end == 7, r, "LA-10 a node without a line stays where it is");
            LiftActRules.FarEnd(0, (n, into) => { into.Add((n + 1) % 6); if (n != 0) into.Add((n + 5) % 6); }, n => null, out none, out end);
            check(none == null && end == 0, r, "LA-10 a ring ends");
            LiftActRules.FarEnd(0, (n, into) => { into.Add(n + 1); if (n == 2) into.Add(9); if (n > 0) into.Add(n - 1); }, n => n == 5 ? StationRole.Top : (StationRole?)null, out none, out end);
            check(none == null && end == 2, r, "LA-10 a branch is not guessed");
        }

        private static Action<int, List<int>> Chain(int n) => (node, into) =>
        {
            if (node > 0)
                into.Add(node - 1);
            if (node < n - 1)
                into.Add(node + 1);
        };

        private static void Guards(Func<bool, string, string, bool> check)
        {
            // LA-11: the planner's build and an act never run together
            const string b = "lift-act/busy";
            check(LiftActRules.StartRefusal(true, false) == "Busy" && LiftActRules.StartRefusal(true, true) == "Busy", b, "LA-11 an act runs: busy");
            check(LiftActRules.StartRefusal(false, true) == "RunsBusy" && LiftActRules.StartRefusal(false, false) == null, b, "LA-11 no act: only the planner's own work stops it");
            foreach (ActTake step in (ActTake[])Enum.GetValues(typeof(ActTake)))
            {
                check(!LiftActRules.MayTake(step, ActTool.Other), b, $"LA-11 {step}: never out of the player's other tool");
                check(LiftActRules.MayTake(step, ActTool.Free) && LiftActRules.MayTake(step, ActTool.Placer), b, $"LA-11 {step}: goes on with no tool or the placer");
                check(LiftActRules.MayTake(step, ActTool.LiftTool) == (step != ActTake.Top), b, $"LA-11 {step}: the lift tool");
            }

            // LA-12: an error in the build system
            const string e = "lift-act/error";
            for (int m = 0; m < 32; m++)
            {
                bool stood = (m & 1) != 0, built = (m & 2) != 0, taken = (m & 4) != 0, stands = (m & 8) != 0, asked = (m & 16) != 0;
                ActStation got = LiftActRules.AfterError(stood, built, taken, stands, asked);
                check(!(stood || built || taken) || got == ActStation.Keep, e, $"LA-12 case {m}: stood before, built or taken already: stays");
                check(stood || built || taken || !stands || got == ActStation.Take, e, $"LA-12 case {m}: a station of the act that stands goes");
                check(stood || built || taken || stands || got == (asked ? ActStation.TakeWhenPlaced : ActStation.Keep), e, $"LA-12 case {m}: a pending request goes later, else nothing");
            }
        }

        // LA-13: the game's icons on the ghost
        private static void Errors(Func<bool, string, string, bool> check)
        {
            const string g = "lift-act/icons";
            GhostMark M(string error, int priority, bool own = false, StationRole? on = null) => new GhostMark { Error = error, Priority = priority, OwnPart = own, On = on };
            GhostMark ownOverlap = M("OverlapExisting", 200, true, StationRole.Base), warning = M("NoRoadAccess", 100, false, StationRole.Base);
            string Judge(out StationRole? role, params GhostMark[] marks) => LiftActRules.GhostError(marks, out role);
            check(Judge(out _, ownOverlap) == null, g, "LA-13 two new parts that overlap are no error");
            check(Judge(out _, ownOverlap, warning) == null && Judge(out _, warning, ownOverlap) == null, g, "LA-13 a warning beside that overlap is no error");
            check(Judge(out StationRole? on, warning, M("InWater", 200, false, StationRole.Top)) == "InWater" && on == StationRole.Top, g, "LA-13 an error after a warning counts, on its station");
            check(Judge(out on, M("SteepSlope", 200), M("InWater", 250, false, StationRole.Base)) == "InWater" && on == StationRole.Base, g, "LA-13 a station's error goes first");
            check(Judge(out on, M("OverlapExisting", 200)) == "OverlapExisting" && on == null, g, "LA-13 an overlap with a thing that stands counts");
            check(Judge(out _) == "Other" && Judge(out _, warning) == "Other", g, "LA-13 a flagged part without an error icon is an unknown error");
        }

        // LA-14: the price shown is the price paid. A span with something under it
        private static void Price(Func<bool, string, string, bool> check)
        {
            const string p = "lift-act/price";
            check(LiftActRules.SpanCost(80f, 0f, 100, 20) == 1000 && LiftActRules.SpanCost(1f, 0f, 100, 20) == 100, p, "LA-14 pieces of 8 m, at least one");
            check(LiftActRules.SpanCost(80f, 20f, 100, 20) == 1400 && LiftActRules.SpanCost(80f, -30f, 100, 20) == 1000, p, "LA-14 a tall tower makes the span dearer, a low one not cheaper");
            LiftTypeDef type = SkiCatalog.Lifts[0];
            for (int m = 0; m < 4; m++)
            {
                bool hasBase = (m & 1) != 0, hasTop = (m & 2) != 0;
                var order = new LiftOrder("T", type, 0f, new float2(0f, 300f), LiftActRules.WholeCost(type, 123456, hasBase, hasTop));
                check(order.StillToPay(hasBase, hasTop) == 123456, p, $"LA-14 case {m}: the queue asks for the price the preview showed");
            }
            float3 a = new float3(0f, 100f, 0f), b = new float3(0f, 110f, 60f);
            Func<float2, float> At(float x, float z) => s => math.distance(s, new float2(x, z));
            check(LiftActRules.InSpan(a, b, 5f, 4f, 112f, At(3f, 30f)), p, "LA-14 a roof in the span's box");
            check(!LiftActRules.InSpan(a, b, 5f, 4f, 105f, At(3f, 30f)), p, "LA-14 a roof under the box");
            check(!LiftActRules.InSpan(a, b, 5f, 4f, 112f, At(9f, 30f)), p, "LA-14 a roof beside the box");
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
