// What a lift plan costs, counted and never timed, on synthetic mountains with 0 to 8 crossed lifts. Where-tags `plan-cost/...`.
// PW-1 the shortcuts change nothing: every line that the search without them (LiftTowerPlanner.Exhaustive) can build gets the same towers. All
//      five types, 300 m to the longest lift, pins, removed spots, roads, loose ends. No row differs from the exact judge.
// PW-2 the cost at rest and under a moving cursor (Draft), per type at its longest, with 0 to 8 crossings, also ones no towers can meet.
// PW-3 the slow lines of the field: a T-bar over a detachable it cannot clear, and long lines over five lifts, one of the same type.
// PW-4 a draft is a fair picture: the same verdict on almost every line, and the towers within one or two.
// PW-5 a line that meets a crossing as it stands is built so. A fixed tower under the crossed rope is the reason of the refusal.
// LIFTBATCH_ONLY=plancost=<seeds>=<file>: one text line per case, to compare two versions of the planner.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class PlanCostTests
    {
        private static readonly List<string> s_Report = new List<string>();
        public static IReadOnlyList<string> Report => s_Report;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Report.Clear();
            Pw1Shortcuts(check);
            Pw2Cost(check);
            Pw3Field(check);
            Pw4Draft(check);
            Pw5AsItStands(check);
        }

        private static void Pw1Shortcuts(Func<bool, string, string, bool> check)
        {
            const string W = "plan-cost/PW-1";
            int lines = 0, same = 0, refused = 0, won = 0;
            foreach (var k in Cases(3))
            {
                var whole = new LiftTowerPlanner { Exhaustive = true };
                LiftLineEdit slow = Case(k.Type, k.Length, k.Seed, k.Crossings, k.Extra, out LiftTerrainSampler at, out LiftTerrainSampler back, whole);
                LiftLineEdit fast = Case(k.Type, k.Length, k.Seed, k.Crossings, k.Extra, out _, out _);
                slow.TakeEdits(fast.Edits);   // the same pins and removed spots, also where the first drawing was refused
                LiftTowerPlan want = slow.Replan(at, back), got = fast.Replan(at, back);
                lines++;
                check(whole.Faults == 0, W, k.Name + ": " + whole.Faults + " row(s) or tower counts differ from the exact judge");
                // Without the shortcuts a crossed line can be refused that has towers (it tries one side at a time), and a T-bar out of its band can
                // hang one long span under a crossing. Neither can be built.
                if (want.CrossingsRefused > 0 || (k.Crossings > 0 && k.Type == "tbar" && !want.Clear))
                {
                    refused++;
                    won += got.CrossingsRefused == 0 && got.Clear ? 1 : 0;
                    continue;
                }
                if (check(Text(got) == Text(want), W, k.Name + ": the towers differ\n    with    " + Text(got) + "\n    without " + Text(want)))
                    same++;
            }
            s_Report.Add("PW-1 " + lines + " lines: " + same + " the same as without the shortcuts, " + refused + " that it cannot build (" + won + " of them have towers now)");
            check(same > 100 && refused > 20, W, "the sweep has both kinds of line: " + same + " / " + refused);
        }

        /// <summary>The most work a plan may do: at rest and at the click, and under a moving cursor. This host does about
        /// 100,000 a millisecond, and the game takes three to five times as long (an estimate). So these are about 150 and 30 ms in the game.</summary>
        private const long MostAtRest = 3500000, MostMoving = 700000;

        private static void Pw2Cost(Func<bool, string, string, bool> check)
        {
            const string W = "plan-cost/PW-2";
            foreach (string type in Types)
            {
                long rest = 0, moving = 0, again = 0;
                string restAt = null, movingAt = null;
                foreach (int crossings in new[] { 0, 1, 4, 6, 8 })
                    for (uint seed = 1; seed <= 12; seed++)
                    {
                        float length = LiftLengthRules.MaxM(type) - 5f;
                        LiftLineEdit e = Case(type, length, seed, crossings, 0, out LiftTerrainSampler at, out LiftTerrainSampler back);
                        long work = e.Replan(at, back).SearchWork;
                        again += e.Replan(at, back).SearchWork == work ? 0 : 1;
                        e.Draft = true;
                        long draft = e.Replan(at, back).SearchWork;
                        if (work > rest) { rest = work; restAt = "#" + seed + " x" + crossings; }
                        if (draft > moving) { moving = draft; movingAt = "#" + seed + " x" + crossings; }
                    }
                s_Report.Add("PW-2 " + type + ": most work at rest " + rest + " (" + restAt + "), moving " + moving + " (" + movingAt + ")");
                check(rest <= MostAtRest, W, type + " at rest: " + rest + " of " + MostAtRest + " (" + restAt + ")");
                check(moving <= MostMoving, W, type + " under a moving cursor: " + moving + " of " + MostMoving + " (" + movingAt + ")");
                check(again == 0, W, type + ": the same line counts the same work");
            }
        }

        private static void Pw3Field(Func<bool, string, string, bool> check)
        {
            const string W = "plan-cost/PW-3";
            var lines = new (string Type, float Length, (string Type, float At, float Deg, float Up)[] Over, LiftCrossRefusal Why)[]
            {
                ("tbar", 1154f, new[] { ("detachable", 352f, 19f, 9f) }, LiftCrossRefusal.Clearance),
                ("fixedGrip", 2965f, new[] { ("fixedGrip", 425f, 73f, 7f), ("fixedGrip", 206f, 80f, 7f), ("gondola", 553f, 48f, 2f), ("tram", 654f, 75f, 50f) }, LiftCrossRefusal.SameType),
                ("detachable", 3453f, new[] { ("fixedGrip", 425f, 73f, 2f), ("fixedGrip", 206f, 80f, 2f), ("gondola", 553f, 48f, 2f), ("detachable", 3250f, 42f, 8f), ("tram", 654f, 75f, 50f) }, LiftCrossRefusal.SameType),
                ("gondola", 3660f, new[] { ("fixedGrip", 425f, 73f, 2f), ("fixedGrip", 206f, 80f, 2f), ("gondola", 553f, 48f, 8f), ("detachable", 3250f, 42f, 8f), ("tram", 654f, 75f, 50f) }, LiftCrossRefusal.SameType),
            };
            foreach (var (type, length, over, why) in lines)
            {
                LiftLineEdit bare = Case(type, length, 3, 0, 0, out LiftTerrainSampler at, out LiftTerrainSampler back);
                long free = bare.Replan(at, back).SearchWork;
                LiftLineEdit e = Case(type, length, 3, 0, 0, out _, out _);
                e.Crossings = Array.ConvertAll(over, x => Crossed(x.Type, x.At, at(x.At, 0f) + x.Up, x.Deg, 0.1f, 60f));
                LiftTowerPlan p = e.Replan(at, back);
                string key = LiftLineInput.CrossKey(p, false, out bool refused, out float needM);
                check(refused && key == (why == LiftCrossRefusal.SameType ? "CROSS_SAME_TYPE" : "CROSS_CLEARANCE"), W, type + ": refused for the right reason, got " + key);
                check(why == LiftCrossRefusal.SameType || needM > 0f, W, type + ": the separation it needs is named (" + needM + ")");
                check(p.SearchWork <= free + 20000, W, type + ": a line that cannot be built costs one plan (" + p.SearchWork + ", without crossings " + free + ")");
                check(p.Nodes.Length == bare.Plan.Nodes.Length, W, type + ": and shows the line as it would stand without them");
                s_Report.Add("PW-3 " + type + " " + length + " m, " + over.Length + " crossing(s): " + key + ", work " + p.SearchWork + " (without crossings " + free + ")");
            }
        }

        private static void Pw4Draft(Func<bool, string, string, bool> check)
        {
            const string W = "plan-cost/PW-4";
            int lines = 0, verdict = 0, far = 0, most = 0, held = 0;
            foreach (var k in Cases(8))
            {
                if (k.Extra != 0)
                    continue;   // a line under the cursor has no pins
                LiftLineEdit e = Case(k.Type, k.Length, k.Seed, k.Crossings, 0, out LiftTerrainSampler at, out LiftTerrainSampler back);
                LiftTowerPlan exact = e.Replan(at, back);
                e.Draft = true;
                LiftTowerPlan draft = e.Replan(at, back);
                check(draft.LengthM == exact.LengthM && draft.Constants.TypeId == exact.Constants.TypeId, W, k.Name + ": the same line");
                lines++;
                bool ok = exact.CrossingsRefused == 0 && exact.Clear, okDraft = draft.CrossingsRefused == 0 && draft.Clear;
                verdict += ok == okDraft ? 1 : 0;
                // What the player reads while the mouse travels: a refusal there is one at rest too
                LiftLineInput.CrossKey(draft, false, out bool said, out _, draft: true);
                LiftLineInput.CrossKey(draft, false, out bool found, out _);
                LiftLineInput.CrossKey(exact, false, out bool refused, out _);
                check(!said || refused, W, k.Name + ": the draft says a refusal that the exact plan does not have");
                TBarRefusal bar = LiftLineInput.TBarLine(draft, e.BaseIsB == true, false, at, false, null, 0f, draft: true);
                check(bar == TBarRefusal.None || LiftLineInput.TBarLine(exact, e.BaseIsB == true, false, at, false, null) != TBarRefusal.None, W, k.Name + ": the draft says " + bar + ", the exact plan nothing");
                held += found && !said ? 1 : 0;
                if (!ok || !okDraft)
                    continue;
                int off = math.abs(draft.LineTowers - exact.LineTowers);
                most = math.max(most, off);
                far += off > 2 ? 1 : 0;
            }
            s_Report.Add("PW-4 " + lines + " drafts: " + verdict + " with the exact plan's verdict, " + far + " more than two towers off (most " + most + "), " + held + " refusals held back until the mouse rests");
            check(held > 10, W, "the sweep has drafts with a refusal to hold back: " + held);
            check(verdict >= 0.9f * lines, W, "the draft's verdict holds at rest on " + verdict + " of " + lines);
            check(far <= 0.03f * lines, W, far + " of " + lines + " drafts are more than two towers off");
        }

        private static void Pw5AsItStands(Func<bool, string, string, bool> check)
        {
            const string W = "plan-cost/PW-5";
            int stands = 0, pins = 0;
            foreach (string type in Types)
                foreach (float length in new[] { 500f, 0.7f * LiftLengthRules.MaxM(type) })
                    for (uint seed = 1; seed <= 6; seed++)
                    {
                        LiftTowerPlan bare = Case(type, length, seed, 0, 0, out LiftTerrainSampler at, out LiftTerrainSampler back).Replan(at, back);
                        if (!bare.Clear || bare.LineTowers < 2)
                            continue;
                        string name = type + " " + length + " m #" + seed, crossed = type == "gondola" ? "detachable" : "gondola";
                        // The crossed rope far down: the plan's record gives this line's height and the separation it needs there
                        LiftPlanCrossing Read(float s)
                        {
                            LiftLineEdit e = Case(type, length, seed, 0, 0, out _, out _);
                            e.Crossings = new[] { Crossed(crossed, s, at(s, 0f) - 60f, 90f, 0f, 200f) };
                            return e.Replan(at, back).Crossings[0];
                        }
                        for (int k = 1; k < bare.Nodes.Length - 2; k += 3)
                        {
                            float mid = 0.5f * (bare.Nodes[k].AlongM + bare.Nodes[k + 1].AlongM);
                            LiftPlanCrossing r = Read(mid);
                            if (r.Refusal != LiftCrossRefusal.None || bare.Nodes[k + 1].AlongM - bare.Nodes[k].AlongM < 40f)
                                continue;
                            float rope = r.CrossedY + r.PlannedM, foot = r.RequiredM - r.CrossedMaxM + bare.Constants.NetHeightMinM,
                                  under = bare.Constants.NetHeightMaxM - r.CrossedMinM + foot;
                            foreach (float spare in new[] { 0.01f, 0.3f })
                                foreach (bool over in new[] { true, false })
                                {
                                    LiftLineEdit e = Case(type, length, seed, 0, 0, out _, out _);
                                    e.Crossings = new[] { Crossed(crossed, mid, over ? rope - r.RequiredM - spare : rope + under + spare, 90f, 0f, 200f) };
                                    LiftTowerPlan p = e.Replan(at, back);
                                    check(p.Clear && p.CrossingsRefused == 0, W, name + ": crossed at " + mid + " m, " + spare + " m to spare " + (over ? "over" : "under") + " it: " + p.Crossings[0].Refusal +
                                          ", planned " + p.Crossings[0].PlannedM + " of " + p.Crossings[0].RequiredM);
                                    stands++;
                                }
                        }
                        int t = 1 + bare.LineTowers / 2;
                        float pin = bare.Nodes[t].AlongM;
                        LiftPlanCrossing low = Read(0.5f * (pin + bare.Nodes[t + 1].AlongM));
                        LiftLineEdit fixedTower = Case(type, length, seed, 0, 0, out _, out _);
                        fixedTower.Replan(at, back);
                        if (low.Refusal != LiftCrossRefusal.None || fixedTower.AddPin(pin) != LiftLineEditResult.Done)
                            continue;
                        fixedTower.Crossings = new[] { Crossed(crossed, pin + 1f, low.CrossedY + low.PlannedM - low.RequiredM - 3f, 90f, 0f, 200f) };
                        foreach (bool draft in new[] { false, true })
                        {
                            fixedTower.Draft = draft;
                            LiftTowerPlan p = fixedTower.Replan(at, back);
                            string key = LiftLineInput.CrossKey(p, false, out bool refused, out _);
                            check(refused && key == "CROSS_OWN_TOWER", W, name + (draft ? " (draft)" : "") + ": a fixed tower stands under the crossed rope at " + pin + " m, got " + key);
                        }
                        pins++;
                    }
            s_Report.Add("PW-5 " + stands + " crossings that the line meets as it stands, " + pins + " with a fixed tower under them");
            check(stands > 200 && pins > 20, W, "the sweep has both: " + stands + " / " + pins);
        }

        internal static readonly string[] Types = { "tbar", "fixedGrip", "detachable", "gondola", "tram" };

        internal static LiftPlanCrossing Crossed(string type, float along, float y, float angleDeg, float slope, float towerM)
        {
            LiftTowerPlanConstants cc = LiftTowerPlanConstants.For(type);
            LiftTowerPlanConstants.NetHeightRange(type, out float lo, out float hi);
            return new LiftPlanCrossing
            {
                AlongM = along, CrossedY = y, CrossedSlope = slope, AngleDeg = angleDeg, CrossedWidthM = 2f * cc.HalfWidthM, CrossedMinM = lo, CrossedMaxM = hi,
                TowerDistM = towerM, StationDistM = float.PositiveInfinity, CrossedClearM = cc.StationClearM, CrossedHeadHalfM = cc.HalfWidthM, CrossedType = type,
            };
        }

        /// <summary>One line of the synthetic mountain. <paramref name="extra"/>: 1 pins, 2 a removed spot, 3 roads, 4 a loose end.</summary>
        internal static LiftLineEdit Case(string type, float length, uint seed, int crossings, int extra, out LiftTerrainSampler at, out LiftTerrainSampler back, LiftTowerPlanner planner = null)
        {
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For(type);
            var rng = new Unity.Mathematics.Random(seed * 7919u + (uint)length);
            float grade = rng.NextFloat(-0.4f, 0.4f), a1 = rng.NextFloat(0f, 60f), l1 = rng.NextFloat(200f, 700f), a2 = rng.NextFloat(0f, 4f), l2 = rng.NextFloat(20f, 90f),
                  p1 = rng.NextFloat(0f, 6f), tilt = rng.NextFloat(-0.1f, 0.1f);
            Func<float, float, float> h = (s, l) => 1500f + grade * s + a1 * math.sin(s / l1 + p1) + a2 * math.sin(s / l2) + tilt * l;
            at = (s, l) => h(s, l);
            back = (s, l) => h(length - s, -l);
            float anchor = type == "detachable" ? 3.70f : type == "gondola" ? 4.85f : type == "tram" ? 16f : type == "tbar" ? 3.40f : 5.84f;
            float ya = h(0f, 0f), yb = h(length, 0f);
            var e = new LiftLineEdit(c, new float3(0f, ya, 0f), new float3(length, yb, 0f), ya + anchor, yb + anchor, extra != 4, true, planner);
            e.AnchorRunB = 3.9f;
            if (extra != 4)
                e.AnchorRunA = 4.9f;
            if (type == "tbar")
                e.BaseIsB = yb < ya;
            if (crossings > 0)
            {
                var xs = new LiftPlanCrossing[crossings];
                for (int i = 0; i < crossings; i++)
                {
                    string t;
                    do t = Types[rng.NextInt(0, Types.Length)]; while (t == type);
                    float s = length * (i + rng.NextFloat(0.25f, 0.75f)) / crossings;
                    float up = t == "tram" ? rng.NextFloat(20f, 60f) : t == "tbar" ? rng.NextFloat(0f, 1f) : rng.NextFloat(0f, 9f);
                    xs[i] = Crossed(t, s, h(s, 0f) + up, rng.NextFloat(20f, 90f), rng.NextFloat(0f, 0.3f), rng.NextFloat(12f, 120f));
                }
                e.Crossings = xs;
            }
            if (extra == 3)
                e.Keepouts = new[] { new float2(0.2f * length, 0.2f * length + 25f), new float2(0.5f * length, 0.5f * length + 12f), new float2(0.7f * length, 0.7f * length + 40f) };
            if (extra == 1 || extra == 2)
            {
                e.Replan(at, back);
                if (extra == 1)
                {
                    e.AddPin(0.31f * length);
                    e.AddPin(0.62f * length);
                }
                else if (e.Plan.LineTowers > 0)
                    e.RemoveTower(e.Plan.Nodes[e.Plan.LineTowers / 2 + 1].AlongM);
            }
            return e;
        }

        internal static string Text(LiftTowerPlan p)
        {
            var sb = new StringBuilder();
            if (p.CrossingsRefused > 0)
                return "REFUSED";
            sb.Append(p.Clear ? "clear" : "short");
            foreach (LiftPlanCrossing x in p.Crossings)
                sb.Append(' ').Append(x.Side);
            for (int i = 1; i < p.Nodes.Length - 1; i++)
                sb.Append(' ').Append(p.Nodes[i].AlongM.ToString("F2", CultureInfo.InvariantCulture)).Append('/').Append(p.Nodes[i].Member).Append('/').Append((int)p.Nodes[i].Head)
                  .Append('/').Append((int)p.Nodes[i].Flags);
            return sb.ToString();
        }

        internal static IEnumerable<(string Name, string Type, float Length, uint Seed, int Crossings, int Extra)> Cases(int seeds)
        {
            foreach (string type in Types)
            {
                float max = LiftLengthRules.MaxM(type);
                foreach (float length in new[] { 300f, 0.35f * max, 0.65f * max, 0.97f * max })
                    for (uint seed = 1; seed <= seeds; seed++)
                        foreach (int crossings in new[] { 0, 1, 2, 5 })
                            if (crossings == 0 || length > 400f)
                            {
                                int extra = crossings == 0 ? (int)(seed % 5) : seed % 4 == 0 ? 1 + (int)(seed / 4 % 4) : 0;
                                yield return ($"{type} {length:F0} m #{seed} x{crossings} e{extra}", type, length, seed, crossings, extra);
                            }
            }
        }

        public static int Dump(string what)
        {
            int cut = what.IndexOf('='), seeds = int.Parse(what.Substring(0, cut), CultureInfo.InvariantCulture);
            string file = what.Substring(cut + 1);
            using (var w = new StreamWriter(file))
                foreach (var k in Cases(seeds))
                {
                    LiftLineEdit e = Case(k.Type, k.Length, k.Seed, k.Crossings, k.Extra, out LiftTerrainSampler at, out LiftTerrainSampler back);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    LiftTowerPlan p = e.Replan(at, back);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    e.Draft = true;
                    sw.Restart();
                    LiftTowerPlan d = e.Replan(at, back);
                    w.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} | {1} | {2:F1} | {3} | {4:F1} | {5} | {6}", k.Name, Text(p), ms, p.SearchWork, sw.Elapsed.TotalMilliseconds, d.SearchWork,
                                              Text(d)));
                }
            return 0;
        }
    }
}
