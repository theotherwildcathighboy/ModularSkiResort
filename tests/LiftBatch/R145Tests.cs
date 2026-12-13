// R145Tests - lifts and riders as a skier sees them. Where-tags `lr/LR-*`.
// - LR-SPACE  the chair slots after a count change (LiftMoverMath.PlanSlots / EvenInOrder): an old save of a check session (a
//               1,254 m fixed-grip line, its old 9.5 m pitch, the load's respace cutting each section's tail to 95 chairs per side)
//               re-spaces to even gaps in the old order; an even set stays put; carried, it kept the 9.5 m median with 17-47 m holes;
//               the plan table (carry, even in order, seed, grid); degenerate inputs.
// - LR-TREES  the load pass over built lines (LiftTreeCorridor.Refell): trees in a corridor fall, outside stand, well under the carriers
//               stand, on a station footprint fall at any height; the widest type that reaches a tree decides; idempotent (a second
//               pass over the survivors fells nothing); the wiring (Deleted, the build's filter, once per load, registered).
// - LR-POLES  the triple's poles in the riders' hands: the grips' middle at the clip's hands (y 0.631, z 0.373), the quad's unchanged.
// - LR-PACE   the pace by crowd on the check city's mix (468 outing, 73 ski day): outing skiers get the same stays as ski-day skiers
//               (SkiOutingRules.StayFrames by level), the day they have is shorter (intakes to 13:00, capped at closing); the report
//               shows laps per crowd with and without lunch (PaceSimTests.Simulate).
// - LR-WALK   the walk carry gate is unchanged (the people CARRY gate) and the bridge op reports each drawn walker's body, pair and carrier yaw.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class R145Tests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Space();
            Trees();
            Poles();
            Pace();
            Walk();
            s_Check = null;
        }

        // ================================================================ LR-SPACE

        private static void Gaps(IReadOnlyList<double> offsets, double length, out double min, out double max, out double median, out double mean)
        {
            var sorted = new List<double>(offsets);
            sorted.Sort();
            var gaps = new List<double>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
                gaps.Add(i + 1 < sorted.Count ? sorted[i + 1] - sorted[i] : sorted[0] + length - sorted[i]);
            gaps.Sort();
            min = gaps.Count > 0 ? gaps[0] : 0;
            max = gaps.Count > 0 ? gaps[gaps.Count - 1] : 0;
            median = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0;
            double sum = 0;
            foreach (double g in gaps)
                sum += g;
            mean = gaps.Count > 0 ? sum / gaps.Count : 0;
        }

        /// <summary>The cyclic order of the chairs by offset (indices), rotated to start at chair 0.</summary>
        private static List<int> Order(IReadOnlyList<double> offsets, double length)
        {
            var idx = new List<int>();
            for (int i = 0; i < offsets.Count; i++)
                idx.Add(i);
            idx.Sort((a, b) => (((offsets[a] % length) + length) % length).CompareTo(((offsets[b] % length) + length) % length));
            int at = idx.IndexOf(0);
            var rot = new List<int>();
            for (int k = 0; k < idx.Count; k++)
                rot.Add(idx[(at + k) % idx.Count]);
            return rot;
        }

        private static void Space()
        {
            const string W = "lr/LR-SPACE";
            // the plan table
            s_Check(LiftMoverMath.PlanSlots(190, 190, true, 190) == LiftMoverMath.SlotPlan.Carry, W, "same chairs, same count: carry");
            s_Check(LiftMoverMath.PlanSlots(190, 190, true, 264) == LiftMoverMath.SlotPlan.EvenInOrder, W, "same chairs, fewer: even in order");
            s_Check(LiftMoverMath.PlanSlots(190, 190, true, -1) == LiftMoverMath.SlotPlan.EvenInOrder, W, "no previous loop of the pair: even in order");
            s_Check(LiftMoverMath.PlanSlots(190, 0, true, 190) == LiftMoverMath.SlotPlan.Seed, W, "no chair rode before: seed");
            s_Check(LiftMoverMath.PlanSlots(190, 120, true, 190) == LiftMoverMath.SlotPlan.Grid, W, "a mix of old and new chairs: grid");
            s_Check(LiftMoverMath.PlanSlots(190, 190, false, 190) == LiftMoverMath.SlotPlan.Grid, W, "a new loop length: grid");
            s_Check(LiftMoverMath.PlanSlots(0, 0, true, 0) == LiftMoverMath.SlotPlan.Seed, W, "an empty loop: seed (writes nothing)");

            // the census shape: a 1,254 m line, a loop of 2 x 1,254 + 2 x the bullwheel half turn (2.8 m radius)
            double length = 2.0 * 1254.0 + 2.0 * Math.PI * 2.8;
            int oldN = (int)Math.Round(length / 9.5);   // the old pitch
            var old = new List<double>(oldN);
            var rnd = new System.Random(145);
            for (int i = 0; i < oldN; i++)
                old.Add(i * length / oldN + (rnd.NextDouble() - 0.5) * 0.02);
            // the load's respace: 10 sections per side, each keeps its first chairs (SubObjectSystem reuses by align index, deletes the tail)
            const int sections = 20, keepTotal = 190;
            var kept = new List<double>(keepTotal);
            var keptIds = new List<int>();
            double sectionL = length / sections;
            var bySection = new List<int>[sections];
            for (int s = 0; s < sections; s++)
                bySection[s] = new List<int>();
            for (int i = 0; i < oldN; i++)
                bySection[Math.Min(sections - 1, (int)(old[i] / sectionL))].Add(i);
            int per = keepTotal / sections, extra = keepTotal - per * sections;
            for (int s = 0; s < sections; s++)
            {
                int keep = per + (s < extra ? 1 : 0);
                for (int k = 0; k < keep && k < bySection[s].Count; k++)
                {
                    kept.Add(old[bySection[s][k]]);
                    keptIds.Add(bySection[s][k]);
                }
            }
            Gaps(kept, length, out double cMin, out double cMax, out double cMed, out double cMean);
            s_Check(kept.Count == keepTotal, W, $"the census shape keeps {kept.Count} chairs, not {keepTotal}");
            s_Check(cMed < 10.0 && cMax > 17.0, W, $"the carried shape no longer reproduces the check (median {cMed:F1}, max {cMax:F1})");
            var even = new double[kept.Count];
            double moved = LiftMoverMath.EvenInOrder(kept, length, even);
            Gaps(even, length, out double eMin, out double eMax, out double eMed, out double eMean);
            double pitch = length / kept.Count;
            s_Check(Math.Abs(eMin - pitch) < 1e-6 && Math.Abs(eMax - pitch) < 1e-6, W, $"re-spaced gaps {eMin:F4}..{eMax:F4} m, not all {pitch:F4}");
            List<int> before = Order(kept, length), after = Order(even, length);
            bool same = before.Count == after.Count;
            for (int i = 0; same && i < before.Count; i++)
                same = before[i] == after[i];
            s_Check(same, W, "the chairs changed their order around the loop");
            s_Check(moved < length / 2.0, W, $"a chair moved {moved:F1} m (more than half the loop)");
            // an even set stays put (the next rebuild, or a re-space of an already even loop)
            var again = new double[even.Length];
            double movedAgain = LiftMoverMath.EvenInOrder(even, length, again);
            s_Check(movedAgain < 1e-6, W, $"an even set moved {movedAgain:E2} m");
            // degenerate inputs write nothing
            s_Check(LiftMoverMath.EvenInOrder(new List<double>(), length, new double[0]) == 0.0, W, "no chairs");
            s_Check(LiftMoverMath.EvenInOrder(kept, 0.0, even) == 0.0, W, "a zero loop");
            var one = new double[1];
            LiftMoverMath.EvenInOrder(new List<double> { 37.5 }, length, one);
            s_Check(Math.Abs(one[0] - 37.5) < 1e-6, W, "one chair stays where it is");
            // wrap: offsets past the length and negative ones
            var wrap = new List<double> { -5.0, length + 3.0, 100.0 };
            var wrapOut = new double[3];
            LiftMoverMath.EvenInOrder(wrap, length, wrapOut);
            Gaps(wrapOut, length, out double wMin, out double wMax, out _, out _);
            s_Check(Math.Abs(wMin - length / 3) < 1e-6 && Math.Abs(wMax - length / 3) < 1e-6, W, "wrapped offsets re-space evenly");
            // the wiring: the rebuild plans every loop and re-spaces in order
            string pin = Read("mod/SkiResortMod/Systems/ChairPinSystem.cs", W);
            if (pin != null)
                s_Check(pin.Contains("LiftMoverMath.PlanSlots(n, carriedChairs, lengthSame, previousCount)") &&
                        pin.Contains("LiftMoverMath.EvenInOrder(m_EvenScratch, loop.m_Length, even)") &&
                        pin.Contains("previousCounts[(old.m_BaseStation, old.m_TopStation)] = old.m_Chairs.Count;"), W,
                        "ChairPinSystem no longer plans the slots with PlanSlots / EvenInOrder");
            Report.Add($"SPACE 1,254 m line ({length:F0} m loop), {oldN} chairs at 9.5 m cut to {kept.Count}: carried gaps {cMin:F1}..{cMax:F1} m " +
                       $"(median {cMed:F1}, mean {cMean:F1}); re-spaced in order {eMin:F2}..{eMax:F2} m, the largest move {moved:F1} m");
            Seeded();
        }

        /// <summary>r152 (D-gap of the r150 check): a new lift's chairs start from where the line spawned them (the Seed plan). The line
        /// spawns per edge (EvenSpacing, n = (int)(L / s - 0.5) per edge, SubObjectSystem.cs:1743) and nothing on the bullwheel arcs or
        /// the terminal runs, so the seeded loop kept one hole of about two pitches per side (11.4 m pitch, one 22.7 m gap per side).
        /// EvenSeeded closes the loop up to the even pitch in the chairs' order.</summary>
        private static void Seeded()
        {
            const string W = "lr/LR-SPACE-SEED";
            // a new fixed-grip: two 640 m sides of 2 edges each, the bullwheel half turns (2.8 m radius) and two 3 m terminal runs
            const double edge = 320.0, s = 11.4, arc = Math.PI * 2.8, run = 3.0;
            double side = 2 * edge;
            double length = 2 * side + 2 * arc + 2 * run;
            var spawn = new List<double>();
            double at = 0.0;
            for (int sd = 0; sd < 2; sd++)
            {
                for (int e = 0; e < 2; e++)
                {
                    int n = (int)(edge / s - 0.5);
                    double pitch = edge / (n + 1);
                    for (int k = 1; k <= n; k++)
                        spawn.Add(at + e * edge + k * pitch);
                }
                at += side + arc + run;   // the turn: no chair on the arc or the run
            }
            Gaps(spawn, length, out double sMin, out double sMax, out double sMed, out _);
            s_Check(sMax > 1.6 * sMed, W, $"the spawn shape no longer has the turn hole (median {sMed:F1}, max {sMax:F1})");
            var seeded = new List<double>(spawn);
            var scratch = new List<double>();
            double moved = LiftMoverMath.EvenSeeded(seeded, length, scratch);
            Gaps(seeded, length, out double eMin, out double eMax, out _, out _);
            double even = length / seeded.Count;
            s_Check(Math.Abs(eMin - even) < 1e-6 && Math.Abs(eMax - even) < 1e-6, W, $"seeded gaps {eMin:F3}..{eMax:F3} m, not all {even:F3}");
            List<int> before = Order(spawn, length), after = Order(seeded, length);
            bool same = before.Count == after.Count;
            for (int i = 0; same && i < before.Count; i++)
                same = before[i] == after[i];
            s_Check(same, W, "the seeded chairs changed their order around the loop");
            s_Check(moved < sMax, W, $"a seeded chair moved {moved:F1} m (more than the largest hole {sMax:F1} m)");
            double again = LiftMoverMath.EvenSeeded(seeded, length, scratch);
            s_Check(again < 1e-6, W, $"a loop that already ran (even) moved {again:E2} m on a restart seed");
            var none = new List<double>();
            s_Check(LiftMoverMath.EvenSeeded(none, length, scratch) == 0.0 && none.Count == 0, W, "no chairs: nothing written");
            var one = new List<double> { 12.5 };
            s_Check(LiftMoverMath.EvenSeeded(one, 0.0, scratch) == 0.0 && one[0] == 12.5, W, "a zero loop: nothing written");
            string pin = Read("mod/SkiResortMod/Systems/ChairPinSystem.cs", W);
            if (pin != null)
            {
                int seed = pin.IndexOf("if (TrySeedFromPositions(loop, PhaseOf(loop, seedTimeS), out SeedRefusal refusal))", StringComparison.Ordinal);
                int even2 = pin.IndexOf("LiftMoverMath.EvenSeeded(loop.m_Offsets, loop.m_Length, m_SeedEven)", StringComparison.Ordinal);
                s_Check(seed >= 0 && even2 > seed && even2 - seed < 600, W, "ChairPinSystem no longer closes a seeded loop up with EvenSeeded");
            }
            Report.Add($"SEED new 1,280 m fixed-grip ({length:F0} m loop), {spawn.Count} spawned chairs: gaps {sMin:F1}..{sMax:F1} m (median {sMed:F1}); " +
                       $"closed up to {eMin:F2}..{eMax:F2} m, the largest move {moved:F1} m");
        }

        // ================================================================ LR-TREES

        private static LiftTypeDef Type(string id)
        {
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
                if (d.Id == id)
                    return d;
            throw new InvalidOperationException("no lift type " + id);
        }

        private static void Trees()
        {
            const string W = "lr/LR-TREES";
            LiftTypeDef fg = Type("fixedGrip"), gon = Type("gondola");
            // a fixed-grip line west to east at z 0, rope 15 m up over flat ground in 100 m spans; a gondola line north to south at x 500,
            // rope 30 m up in 100 m spans
            var fgLine = new LiftTreeCorridor.TypedLine { Def = fg };
            for (int k = 0; k < 4; k++)
                fgLine.Segments.Add(new LiftTreeCorridor.Segment(new float3(100f * k, 15f, 0f), new float3(100f * (k + 1), 15f, 0f)));
            fgLine.Segments.Add(new LiftTreeCorridor.Segment(new float2(400f, 0f), new float2(410f, 0f)));   // a station stub, plan only
            var gonLine = new LiftTreeCorridor.TypedLine { Def = gon };
            for (int k = -4; k < 4; k++)
                gonLine.Segments.Add(new LiftTreeCorridor.Segment(new float3(500f, 30f, 100f * k), new float3(500f, 30f, 100f * (k + 1))));
            var lines = new List<LiftTreeCorridor.TypedLine> { fgLine, gonLine };
            // the top station: 10 x 16 m at (420, 0, 0), unturned
            var feet = new List<LiftTreeCorridor.Footprint>
            {
                LiftTreeCorridor.FootprintOf(new float3(420f, 0f, 0f), quaternion.identity, new float3(-5f, 0f, -8f), new float3(5f, 8f, 8f)),
            };
            float half = LiftTreeCorridor.HalfWidthM(fg);
            var cases = new List<(string What, float2 P, float Crown, float Top, LiftTreeCorridor.RefellVerdict Want)>
            {
                ("a spruce on the FG line", new float2(150f, 0f), 2f, 16f, LiftTreeCorridor.RefellVerdict.Corridor),
                ("a trunk just inside the FG half width", new float2(150f, half - 0.05f), 0.5f, 16f, LiftTreeCorridor.RefellVerdict.Corridor),
                ("a wide crown reaching the FG envelope", new float2(150f, LiftTreeCorridor.EnvelopeHalfM(fg) + 4f), 4f, 16f, LiftTreeCorridor.RefellVerdict.Corridor),
                ("a small tree just outside the FG corridor", new float2(150f, half + 1f), 0.5f, 16f, LiftTreeCorridor.RefellVerdict.Stands),
                ("a sapling well under the FG chairs", new float2(200f, 0f), 1f, 3f, LiftTreeCorridor.RefellVerdict.UnderCarriers),
                ("a tree on the plan-only stub", new float2(405f, 1f), 1f, 3f, LiftTreeCorridor.RefellVerdict.Corridor),
                ("a sapling on the station footprint", new float2(421f, 2f), 0.5f, 1f, LiftTreeCorridor.RefellVerdict.Footprint),
                ("a tall tree in the gondola corridor", new float2(505f, 100f), 2f, 31f, LiftTreeCorridor.RefellVerdict.Corridor),
                ("a tree under the gondola cabins", new float2(505f, 100f), 2f, 12f, LiftTreeCorridor.RefellVerdict.UnderCarriers),
                ("a tree in the gondola corridor, outside the FG one", new float2(493f, -200f), 1f, 31f, LiftTreeCorridor.RefellVerdict.Corridor),
                ("a tree far from both lines", new float2(250f, 60f), 3f, 20f, LiftTreeCorridor.RefellVerdict.Stands),
            };
            int felled = 0;
            var survivors = new List<(float2 P, float Crown, float Top)>();
            foreach (var c in cases)
            {
                LiftTreeCorridor.RefellVerdict v = LiftTreeCorridor.Refell(c.P, c.Crown, c.Top, feet, lines);
                s_Check(v == c.Want, W, $"{c.What}: {v}, expected {c.Want}");
                if (v == LiftTreeCorridor.RefellVerdict.Corridor || v == LiftTreeCorridor.RefellVerdict.Footprint)
                    felled++;
                else
                    survivors.Add((c.P, c.Crown, c.Top));
            }
            // the same rule as a build: a tree the build fells (Fells with heights) the load pass fells too
            for (float x = 10f; x < 400f; x += 37f)
                for (float z = -20f; z <= 20f; z += 1.7f)
                    foreach (float top in new[] { 3f, 9f, 15f })
                    {
                        var p = new float2(x, z);
                        bool build = LiftTreeCorridor.Fells(p, 2f, top, fgLine.Segments, fg);
                        var only = new List<LiftTreeCorridor.TypedLine> { fgLine };
                        LiftTreeCorridor.RefellVerdict v = LiftTreeCorridor.Refell(p, 2f, top, null, only);
                        bool load = v == LiftTreeCorridor.RefellVerdict.Corridor;
                        if (build != load)
                            s_Check(false, W, $"({x}, {z}) top {top}: the build fells {build}, the load pass {load}");
                    }
            // idempotent: the survivors stand on the next load
            int second = 0;
            foreach (var s in survivors)
            {
                LiftTreeCorridor.RefellVerdict v = LiftTreeCorridor.Refell(s.P, s.Crown, s.Top, feet, lines);
                if (v == LiftTreeCorridor.RefellVerdict.Corridor || v == LiftTreeCorridor.RefellVerdict.Footprint)
                    second++;
            }
            s_Check(second == 0, W, $"a second load pass fells {second} tree(s)");
            s_Check(LiftTreeCorridor.Refell(new float2(1f, 1f), 1f, 5f, null, null) == LiftTreeCorridor.RefellVerdict.Stands, W, "no lines: stands");
            s_Check(LiftTreeCorridor.MaxFellPerLoad >= LiftTreeCorridor.MaxFellPerBuild, W, "the load cap is under the build cap");
            // the wiring
            string sys = Read("mod/SkiResortMod/Systems/LiftCorridorRefellSystem.cs", W), mod = Read("mod/SkiResortMod/Mod.cs", W),
                   tool = Read("mod/SkiResortMod/Systems/LiftLineToolSystem.Trees.cs", W);
            if (sys != null)
            {
                s_Check(sys.Contains("LiftLineToolSystem.FellableTree(em, e,"), W, "the load pass does not use the build's tree filter");
                s_Check(sys.Contains("em.AddComponent<Deleted>(fell.AsArray());") && !sys.Contains("EndFrameBarrier"), W,
                        "the load pass no longer fells with one batched Deleted at its own phase");
                s_Check(sys.Contains("LiftTreeCorridor.Refell(trunk, crown, top, feet, near)"), W, "the load pass no longer asks LiftTreeCorridor.Refell");
                s_Check(sys.Contains("protected override void OnGameLoadingComplete") && sys.Contains("m_Pending = mode == GameMode.Game;"), W,
                        "the load pass no longer runs once per Game-mode load");
                s_Check(sys.Contains("Lift [trees]: load pass"), W, "the load pass's log line is gone");
                s_Check(!sys.Contains("SetComponentData<Deleted>") && !sys.Contains("DestroyEntity"), W, "the load pass destroys entities");
            }
            if (mod != null)
                s_Check(mod.Contains("updateSystem.UpdateAt<LiftCorridorRefellSystem>(SystemUpdatePhase.Modification4B);"), W,
                          "LiftCorridorRefellSystem is not registered at Modification4B (a Deleted tag must reach Modification5)");
            if (tool != null)
                s_Check(tool.Contains("internal static bool FellableTree(EntityManager em, Entity e,") &&
                        tool.Contains("em.HasComponent<Owner>(e)") && tool.Contains("em.HasComponent<TreeData>(pr.m_Prefab)"), W,
                        "the shared tree filter no longer skips owned trees or non-trees");
            Report.Add($"TREES load pass: {felled} of {cases.Count} cases fall (corridor, stub, footprint, gondola), the rest stand (outside, under " +
                       $"the carriers); a second pass fells {second}; widths FG {LiftTreeCorridor.WidthM(fg):F1} m, gondola {LiftTreeCorridor.WidthM(gon):F2} m");
        }

        // ================================================================ LR-POLES

        private static void Poles()
        {
            const string W = "lr/LR-POLES";
            float3 seat = new float3(0f, 0.5f, 0.1f);
            foreach (byte mode in new[] { RiderGearRules.ModeFixedGrip, RiderGearRules.ModeDetachable })
            {
                RiderGearRules.SeatPoles(mode, seat, 1f, out float3 pos, out quaternion rot);
                float3 grips = pos + math.mul(rot, RiderGearRules.PoleHand);
                float2 want = mode == RiderGearRules.ModeFixedGrip ? new float2(RiderGearRules.HangHandY, RiderGearRules.HangHandZ)
                                                                   : new float2(RiderGearRules.SitHandY, RiderGearRules.SitHandZ);
                float2 got = (grips - seat).yz;
                s_Check(math.distance(got, want) < 1e-4f && math.abs(grips.x - seat.x) < 1e-4f, W,
                        $"mode {mode}: the grips' middle at ({got.x:F3}, {got.y:F3}), expected ({want.x:F3}, {want.y:F3})");
            }
            s_Check(RiderGearRules.HangHandY == 0.631f && RiderGearRules.HangHandZ == 0.373f, W, "the triple's hand point is not the clip's hands");
            Report.Add($"POLES triple grips at the clip's hands ({RiderGearRules.HangHandY:F3}, {RiderGearRules.HangHandZ:F3}); quad over its lap bar " +
                       $"({RiderGearRules.SitHandY:F2}, {RiderGearRules.SitHandZ:F2}); the pair's grips +-{RiderGearRules.PoleHandHalfM:F2} m vs the hands +-0.155 m (the mesh)");
        }

        // ================================================================ LR-PACE

        private static void Pace()
        {
            const string W = "lr/LR-PACE";
            // the rule: an outing skier's stay is drawn by level like a ski day; its deadline is capped at the closing
            for (byte tier = 0; tier < 4; tier++)
            {
                double lo = double.MaxValue, hi = 0;
                for (uint h = 1; h < 4000; h += 7)
                {
                    double hours = SkiOutingRules.StayFrames(h * 2654435761u, 41u, tier) / SkiDayRules.FramesPerHour;
                    lo = Math.Min(lo, hours);
                    hi = Math.Max(hi, hours);
                }
                s_Check(lo >= 4.4 && hi <= 8.1, W, $"tier {tier}: an outing stay {lo:F1}..{hi:F1} h, outside the ski-day stays (4.5-8 h)");
            }
            uint closing = (uint)Math.Round(SkiDayRules.CloseHour * SkiDayRules.FramesPerHour);
            uint late = (uint)Math.Round(12.5 * SkiDayRules.FramesPerHour);
            s_Check(SkiOutingRules.Deadline(late, (uint)(6 * SkiDayRules.FramesPerHour), true, closing) <= closing, W, "a 12:30 start skis past the closing");
            // the check city's mix: 468 outing and 73 ski-day intakes, FG at the shipped spacing (11 m)
            const int skiers = 541;
            double share = 468.0 / 541.0;
            var rows = new StringBuilder();
            double outing0 = 0, day0 = 0, outing1 = 0, day1 = 0, all0 = 0, all1 = 0, hoursOut = 0, hoursDay = 0;
            const int seeds = 3;
            for (int k = 0; k < seeds; k++)
            {
                PaceSimTests.Result a = PaceSimTests.Simulate("corwen", true, SkiCarrierRules.MixCumulative, "adult", skiers, 11f, 1450 + 13 * k, share, false);
                PaceSimTests.Result b = PaceSimTests.Simulate("corwen", true, SkiCarrierRules.MixCumulative, "adult", skiers, 11f, 1450 + 13 * k, share, true);
                outing0 += a.LapsOuting / Math.Max(1, a.NOuting);
                day0 += a.LapsDay / Math.Max(1, a.NDay);
                outing1 += b.LapsOuting / Math.Max(1, b.NOuting);
                day1 += b.LapsDay / Math.Max(1, b.NDay);
                // the ledger's measure: rides over the skiers who rode at least once (skiers count at their first top)
                all0 += (double)a.Rides / Math.Max(1, a.RidersOuting + a.RidersDay);
                all1 += (double)b.Rides / Math.Max(1, b.RidersOuting + b.RidersDay);
                hoursOut += a.HoursOuting / Math.Max(1, a.NOuting);
                hoursDay += a.HoursDay / Math.Max(1, a.NDay);
            }
            outing0 /= seeds; day0 /= seeds; outing1 /= seeds; day1 /= seeds; all0 /= seeds; all1 /= seeds; hoursOut /= seeds; hoursDay /= seeds;
            s_Check(hoursDay > hoursOut, W, $"the ski-day skiers' day ({hoursDay:F1} h) is not longer than the outing skiers' ({hoursOut:F1} h)");
            s_Check(day0 >= outing0, W, $"a ski-day skier ({day0:F2} laps) rides fewer laps than an outing skier ({outing0:F2})");
            s_Check(all1 <= all0 + 1e-9, W, "lunch adds laps");
            Report.Add($"PACE Corwen, 541 intakes (86.5 % outing), FG 11 m, 3 seeds: the day ready to deadline outing {hoursOut:F1} h, ski day {hoursDay:F1} h; " +
                       $"laps outing {outing0:F2} / ski day {day0:F2}, the ledger's rides per skier who rode {all0:F2}; with lunch outing {outing1:F2} / " +
                       $"ski day {day1:F2}, ledger {all1:F2}");
        }

        // ================================================================ LR-WALK

        private static void Walk()
        {
            const string W = "lr/LR-WALK";
            string walk = Read("mod/SkiResortMod/Systems/SkiCarrierSystem.BootWalk.cs", W);
            if (walk != null)
                s_Check(walk.Contains(".Append(\",\\\"facing\\\":\").Append(WalkFacingJson())") && walk.Contains("bodyOff30") && walk.Contains("gearOff30"), W,
                        "the bridge op skier walk no longer reports the walkers' facing (body, pair, carrier yaw)");
        }

        private static string Read(string rel, string w)
        {
            string p = CatalogTests.RepoFile(rel);
            s_Check(p != null, w, rel + " not found");
            return p != null ? File.ReadAllText(p, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }
    }
}
