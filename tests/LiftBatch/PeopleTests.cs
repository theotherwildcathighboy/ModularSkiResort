// The people pass: riders' gear and seats, the skiers' stance, the unload, the line's load point. Where-tags `people/*`.
// - ST-LABEL   ClipLabelRules and SkiStance: the boarders' relabel and its restore write the label fields only. A model of the element
//              (label + the renderer's m_InfoIndex, loaded once per session and never unloaded) through four loads: the whole-element
//              restore reproduces the bind pose (info -1 on a clip counted as loaded) from the second load on; the label restore never does.
//              The source: no whole-element write, WithLabel sets exactly the seven label fields, nothing writes m_InfoIndex.
// - BN-SEAT    every seat of the fixed-grip triple and the detachable quad, skis / regular / goofy, adult / child: the skis' bindings
//              under the clip's boots (Male_Bench_Sitting: ankles +-0.10, boot middle z 0.42) within 6 cm in plan, the ski top at the
//              soles on the triple; a board's front binding under the front foot (left for regular, right for goofy), its empty rear
//              binding at least 0.35 m behind the boots (under the seat), never ahead of them.
// - SEAT       the benches of the catalog: seats inside the bench mesh (CarrierHalfWidthM, a rider's 0.25 m half width), neighbors 0.55 m or more
//              apart; SeatIndexOf reads back every seat of every lift type; FreeSeat; 20 000 random partly occupied chairs boarded by
//              the free-seat rule never seat two riders on one seat (the load-count rule does).
// - UNLOAD     a gondola cabin of 8 at a top, its riders handed off in one frame: with the unload stagger and the lane from the entry
//              on, every pair of moving skiers stays 1 m apart over the glide (the first 10 m of the run reported); the glide ends on the
//              skier's own lane point (no jump at the entry).
// - LOAD       a fixed-grip loop (the bullwheel 0.2 m behind the station's origin, 1.8 m radius) sampled at 256 points with 64 phases:
//              FindLoadPoint finds the straight up lane beside the origin (within 0.1 m, travel within 1 deg of uphill); the old
//              "travel toward the top" rule picks a point on the back of the bullwheel in some phases. AnchorMoves thresholds.
// - POSE       the stance variants (0..2, about a third each over 30 000 bodies, the pin a frame either way), the poles' grips land at
//              StanceHand, and on slopes 0-35 deg with stack rolls the counter-rotated tips keep TipMarginM over the snow.
// - HOURS      the first chair at 09:00, the intake and the carriers' spin-up at 08:30, the copies that follow it.
// - CARRY      the walkers' carried skis in the renderer's frame: the walk writes the carrier at LookRotation(heading), the walker sits
//              on it with an identity Relative (its body faces the heading, as a skier's on a run), the gear at carrier x
//              CarryRotation; the meshes' long axis is +z (skier_gear.py). For 16 headings the pair's long axis points along the walk
//              (plan angle under 0.1 deg), nose down SkisCarryPitchDeg, its top sheet to the walker's right, its middle over the right
//              shoulder; the same for a board.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class PeopleTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Label();
            Bindings();
            Seats();
            Unload();
            Load();
            Pose();
            Hours();
            Carry();
        }

        // ================================================================ ST-LABEL

        private struct Element
        {
            public ClipLabel Label;
            public int Info;
        }

        private const int TypeMove = 3, TypeIdle = 0, ActNone = 0, ActFree = 60, PlayOnce = 0, PlayLoop = 1;

        /// <summary>Four loads of one session: each load restores the last relabel and relabels again, then the renderer loads the clip once
        /// (a session never unloads it). Returns the loads whose boarders drew the rest pose (Body0 info -1 on a loaded clip).</summary>
        private static int Session(bool labelOnly, out string trace)
        {
            var e = new Element
            {
                Label = new ClipLabel { Type = TypeMove, Activity = ActNone, Variation = 54, VariationCount = 69, PropVariation = 0, PropVariationCount = 1, Playback = PlayOnce },
                Info = -1,
            };
            bool loaded = false, saved = false;
            Element savedWhole = default;
            ClipLabel savedLabel = default;
            int tPose = 0;
            var t = new StringBuilder();
            for (int load = 0; load < 4; load++)
            {
                if (saved)
                {
                    if (labelOnly)
                        e.Label = savedLabel;
                    else
                        e = savedWhole;   // the old restore: the whole element saved at the relabel
                }
                savedLabel = e.Label;
                savedWhole = e;
                saved = true;
                e.Label = ClipLabelRules.Boarder(e.Label, TypeIdle, ActFree, PlayLoop);
                // the renderer: a clip not yet loaded is loaded and gets its slot; a loaded one keeps what the element says
                if (!loaded)
                {
                    loaded = true;
                    e.Info = 7;
                }
                bool rest = e.Info < 0;
                if (rest)
                    tPose++;
                t.Append(load == 0 ? "" : " ").Append(rest ? "T" : "ok");
            }
            trace = t.ToString();
            return tPose;
        }

        private static void Label()
        {
            const string W = "people/ST-LABEL";
            int oldBad = Session(false, out string oldTrace), newBad = Session(true, out string newTrace);
            s_Check(oldBad >= 1, W, "the model does not reproduce the bind pose with the whole-element restore: " + oldTrace);
            s_Check(newBad == 0, W, "the label restore draws a rest pose: " + newTrace);
            var orig = new ClipLabel { Type = TypeMove, Activity = 2, Variation = 54, VariationCount = 69, PropVariation = 3, PropVariationCount = 5, Playback = PlayOnce };
            ClipLabel b = ClipLabelRules.Boarder(orig, TypeIdle, ActFree, PlayLoop);
            s_Check(b.Type == TypeIdle && b.Activity == ActFree && b.Variation == 0 && b.VariationCount == 1 && b.PropVariation == 0 &&
                    b.PropVariationCount == 1 && b.Playback == PlayLoop, W, "the boarders' label");
            s_Check(b.Same(ClipLabelRules.Boarder(b, TypeIdle, ActFree, PlayLoop)) && !b.Same(orig), W, "ClipLabel.Same");
            string src = Read("mod/SkiResortMod/Systems/SkiStance.cs", W);
            if (src != null)
            {
                s_Check(!Regex.IsMatch(src, @"clips\[[^\]]+\]\s*=\s*r\.Original\s*;"), W, "the restore writes a saved whole element");
                s_Check(src.Contains("clips[r.Index] = WithLabel(clips[r.Index], r.Original);"), W, "the restore is not label-only");
                s_Check(src.Contains("clips[i] = WithLabel(c, ClipLabelRules.Boarder("), W, "the relabel is not label-only");
                s_Check(!Regex.IsMatch(src, @"m_InfoIndex\s*="), W, "SkiStance writes m_InfoIndex");
                int at = src.IndexOf("internal static AnimationClip WithLabel", StringComparison.Ordinal);
                int end = at < 0 ? -1 : src.IndexOf("return c;", at, StringComparison.Ordinal);
                var set = new SortedSet<string>();
                if (at >= 0 && end > at)
                    foreach (Match m in Regex.Matches(src.Substring(at, end - at), @"c\.(m_\w+)\s*="))
                        set.Add(m.Groups[1].Value);
                string want = "m_Activity,m_Playback,m_PropVariationCount,m_PropVariationIndex,m_Type,m_VariationCount,m_VariationIndex";
                s_Check(string.Join(",", set) == want, W, "WithLabel sets " + string.Join(",", set) + " (want " + want + ")");
            }
            Report.Add($"ST-LABEL four loads: whole-element restore {oldTrace} ({oldBad} bind-pose loads), label restore {newTrace}");
        }

        // ================================================================ BN-SEAT

        private static void Bindings()
        {
            const string W = "people/BN-SEAT";
            byte[] roles = { SkiCarrierRules.BoardNone, SkiCarrierRules.BoardRegular, SkiCarrierRules.BoardGoofy };
            int boardsOnBar = 0;
            foreach (byte mode in new[] { RiderGearRules.ModeFixedGrip, RiderGearRules.ModeDetachable })
            {
                LiftTypeDef def = LiftById(mode == RiderGearRules.ModeFixedGrip ? "fixedGrip" : "detachable");
                if (def == null)
                {
                    s_Check(false, W, "no lift type for mode " + mode);
                    continue;
                }
                int n = def.SeatsPerCarrier;
                float worstPlan = 0f, worstUp = float.MinValue, worstDown = float.MaxValue, rearAhead = float.MinValue, oldEmptyAhead = 0f;
                string worstWho = "";
                for (int seat = 0; seat < n; seat++)
                {
                    float3 at = SkiCustodyRules.SeatOffset(seat, n, true, def.SeatTopM, def.SeatZM);
                    for (int r = 0; r < roles.Length; r++)
                        foreach (bool kid in new[] { false, true })
                        {
                            float scale = kid ? 0.7f : 1f;
                            string who = $"seat {seat} {(r == 0 ? "skis" : r == 1 ? "regular" : "goofy")}{(kid ? " child" : "")}";
                            RiderGearRules.SeatGear(mode, roles[r], SkiCarrierRules.BoardMeshFlip, at, scale, out float3 gp, out quaternion gr);
                            RiderGearRules.SeatBindings(roles[r], gp, gr, out float3 a, out float3 b);
                            float bootZ = at.z + RiderGearRules.SitBootMidZ * scale, sole = at.y + RiderGearRules.SitSoleY;
                            float plan;
                            if (roles[r] == SkiCarrierRules.BoardNone)
                            {
                                float2 left = new float2(at.x - RiderGearRules.SitFootX * scale, bootZ), right = new float2(at.x + RiderGearRules.SitFootX * scale, bootZ);
                                plan = math.max(math.distance(a.xz, left), math.distance(b.xz, right));
                                worstUp = math.max(worstUp, math.max(a.y, b.y) - sole);
                                worstDown = math.min(worstDown, math.min(a.y, b.y) - sole);
                            }
                            else
                            {
                                float2 front = new float2(at.x + RiderGearRules.FrontFootX(roles[r], scale), bootZ);
                                plan = math.distance(a.xz, front);
                                worstUp = math.max(worstUp, a.y - sole);
                                worstDown = math.min(worstDown, a.y - sole);
                                rearAhead = math.max(rearAhead, b.z - (bootZ - 0.35f));
                                s_Check(r != 1 || a.x < at.x, W, who + ": a regular rider's front binding is not on the left");
                                s_Check(r != 2 || a.x > at.x, W, who + ": a goofy rider's front binding is not on the right");
                                // the old pose for the report: the rear binding at the boot, the empty one half a board ahead
                                oldEmptyAhead = math.max(oldEmptyAhead, 2f * RiderGearRules.BoardStanceHalfM);
                                if (mode == RiderGearRules.ModeDetachable)
                                {
                                    // people/BOARD-REST: a board on the quad rests on the foot bar, inside its own seat, never the
                                    // triple's hang (A-b2-chair-side-1006: a board hung 40 deg tail down across the neighbor's skis)
                                    float tiltDeg = math.degrees(math.acos(math.clamp(math.mul(gr, new float3(0f, 1f, 0f)).y, -1f, 1f)));
                                    float hw = RiderGearRules.BoardHalfWidthM, half = RiderGearRules.SeatSpacingM * 0.5f;
                                    s_Check(tiltDeg <= RiderGearRules.BoardRestTiltDeg + 0.5f, "people/BOARD-REST", $"{who}: the board tilts {tiltDeg:F1} deg on the quad");
                                    s_Check(RiderGearRules.OverFootbar(gp.x, hw), "people/BOARD-REST", $"{who}: the board ({gp.x:F3}) is not over the foot bar");
                                    s_Check(gp.x - hw >= at.x - half - 1e-4f && gp.x + hw <= at.x + half + 1e-4f, "people/BOARD-REST",
                                            $"{who}: the board {gp.x - hw:F3}..{gp.x + hw:F3} leaves its seat {at.x - half:F2}..{at.x + half:F2}");
                                    boardsOnBar++;
                                }
                            }
                            if (plan > worstPlan)
                            {
                                worstPlan = plan;
                                worstWho = who;
                            }
                        }
                }
                string name = mode == RiderGearRules.ModeFixedGrip ? "fixed-grip triple" : "detachable quad";
                s_Check(worstPlan <= 0.06f, W, $"{name}: a binding {worstPlan:F3} m from its boot in plan ({worstWho})");
                s_Check(rearAhead <= 0f, W, $"{name}: a board's empty binding {rearAhead:F3} m short of 0.35 m behind the boots");
                if (mode == RiderGearRules.ModeFixedGrip)
                    s_Check(worstDown >= -0.012f && worstUp <= 0.012f, W, $"{name}: the gear's top {worstDown:F3}..{worstUp:F3} m off the soles");
                else
                    s_Check(worstDown >= -0.015f && worstUp <= 0.08f, W, $"{name}: the gear's top {worstDown:F3}..{worstUp:F3} m off the soles (the foot bar)");
                if (mode == RiderGearRules.ModeDetachable)
                    Report.Add($"BOARD-REST detachable quad: {boardsOnBar} boards (every seat, regular / goofy, adult / child) on the foot bar inside their seats");
                Report.Add($"BN-SEAT {name}: bindings within {worstPlan:F3} m of the boots in plan ({worstWho}), top {worstDown:F3}..{worstUp:F3} m " +
                           $"off the soles, the board's empty binding {-rearAhead + 0.35f:F2} m or more behind the boots (was {oldEmptyAhead:F2} m ahead)");
            }
        }

        private static LiftTypeDef LiftById(string id)
        {
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
                if (d.Id == id)
                    return d;
            return null;
        }

        // ================================================================ SEAT

        private static void Seats()
        {
            const string W = "people/SEAT";
            foreach (LiftTypeDef def in SkiCatalog.Lifts)
            {
                bool bench = def.Id == "fixedGrip" || def.Id == "detachable";
                int n = def.SeatsPerCarrier;
                for (int i = 0; i < n; i++)
                {
                    float3 at = SkiCustodyRules.SeatOffset(i, n, bench, def.SeatTopM, def.SeatZM);
                    s_Check(SkiCustodyRules.SeatIndexOf(at, n, bench, def.SeatTopM, def.SeatZM) == i, W, $"{def.Id}: seat {i} does not read back");
                    s_Check(SkiCustodyRules.SeatIndexOf(at + new float3(0.05f, 0.02f, -0.03f), n, bench, def.SeatTopM, def.SeatZM) == i, W,
                            $"{def.Id}: seat {i} a few cm off does not read back");
                }
                if (!bench)
                    continue;
                float minGap = float.MaxValue, maxOut = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    float x = SkiCustodyRules.SeatOffset(i, n, true, def.SeatTopM, def.SeatZM).x;
                    maxOut = math.max(maxOut, math.abs(x) + 0.25f - def.CarrierHalfWidthM);   // the bench mesh's half width
                    if (i + 1 < n)
                        minGap = math.min(minGap, SkiCustodyRules.SeatOffset(i + 1, n, true, def.SeatTopM, def.SeatZM).x - x);
                }
                s_Check(minGap >= 0.55f, W, $"{def.Id}: neighbors {minGap:F2} m apart");
                s_Check(maxOut <= 0f, W, $"{def.Id}: a rider {maxOut:F2} m past the bench's end");
                Report.Add($"SEAT {def.Id}: {n} seats, neighbors {minGap:F2} m apart, the outer riders {-maxOut:F2} m inside the bench's ends");
            }
            s_Check(SkiCustodyRules.FreeSeat(0b110UL, 3) == 0 && SkiCustodyRules.FreeSeat(0b001UL, 3) == 1 && SkiCustodyRules.FreeSeat(0b111UL, 3) == -1 &&
                    SkiCustodyRules.FreeSeat(0UL, 4) == 0 && SkiCustodyRules.FreeSeat(0UL, 0) == -1 && SkiCustodyRules.Take(0UL, 70) == 0UL, W, "FreeSeat / Take");
            // random chairs: some riders stayed on (a ride-on, the down side), then the line boards
            var rng = new Unity.Mathematics.Random(123u);
            int oldShared = 0, newShared = 0, chairs = 20000;
            for (int k = 0; k < chairs; k++)
            {
                int n = rng.NextBool() ? 3 : 4;
                ulong on = 0UL;
                for (int s = 0; s < n; s++)
                    if (rng.NextFloat() < 0.3f)
                        on |= 1UL << s;
                int load = math.countbits(on);
                ulong oldSeats = on, newSeats = on;
                for (int used = load; used < n; used++)
                {
                    if ((oldSeats & (1UL << used)) != 0UL)
                        oldShared++;
                    oldSeats |= 1UL << used;
                    int f = SkiCustodyRules.FreeSeat(newSeats, n);
                    if (f < 0 || (newSeats & (1UL << f)) != 0UL)
                        newShared++;
                    newSeats = SkiCustodyRules.Take(newSeats, f);
                }
                if (newSeats != (1UL << n) - 1UL)
                    newShared++;
            }
            s_Check(newShared == 0, W, $"the free-seat rule seated {newShared} riders on a held seat");
            s_Check(oldShared > 0, W, "the load-count rule shares no seat (the replay lost the fault)");
            Report.Add($"SEAT {chairs} partly occupied chairs: the load-count rule put {oldShared} riders on a held seat, the free-seat rule {newShared}");
        }

        // ================================================================ UNLOAD

        private struct Skier
        {
            public SkiLine Line;
            public SkiPath Path;
            public float S;
        }

        private static float UnloadRun(out float endJump, out float onRun)
        {
            const float Len = 400f, Step = 2f, Half = 15f;
            int nPts = (int)(Len / Step) + 1;
            var c = new float2[nPts];
            var tan = new float2[nPts];
            var half = new float[nPts];
            for (int i = 0; i < nPts; i++)
            {
                c[i] = new float2(0f, -i * Step);
                tan[i] = new float2(0f, -1f);
                half[i] = Half;
            }
            var spine = new UniformSpine(c, tan, half, Step);
            spine.Sample(0f, out float2 entry, out _, out _);
            var skiers = new List<Skier>();
            for (int k = 0; k < 8; k++)
            {
                // a cabin of 8 on the station deck 25 m above the entry: two rows of four, 0.45 m across and 0.6 m along
                float2 from = new float2((k % 4 - 1.5f) * 0.45f, 25f + (k / 4 - 0.5f) * 0.6f);
                uint hash = math.hash(new uint2((uint)k, 91u));
                SkiLine line = SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(SkiCarrierRules.TierOf(hash), hash), SkiCarrierRules.UsableRef(half));
                var path = new SkiPath { SStart = 0f, SEnd = Len, GlideFrom = from, GlideLen = math.max(1f, math.distance(from, entry)) };
                skiers.Add(new Skier { Line = line, Path = path, S = SkiCarrierRules.UnloadStartS(path.Begin, k) });
            }
            endJump = 0f;
            foreach (Skier sk in skiers)
                endJump = math.max(endJump, math.distance(SkiCarrierRules.Point(ref spine, sk.Line, sk.Path, sk.Path.SStart - 1e-3f),
                                                          SkiCarrierRules.Point(ref spine, sk.Line, sk.Path, sk.Path.SStart + 1e-3f)));
            float worst = float.MaxValue;
            onRun = float.MaxValue;
            const float Dt = 1f / 60f;
            for (int f = 0; f < 60 * 40; f++)
            {
                for (int k = 0; k < skiers.Count; k++)
                {
                    Skier sk = skiers[k];
                    SkiPose p = SkiCarrierRules.Pose(ref spine, sk.Line, sk.Path, sk.S);
                    sk.S = SkiCarrierRules.Advance(sk.S, Dt, p);
                    skiers[k] = sk;
                }
                for (int a = 0; a < skiers.Count; a++)
                    for (int b = a + 1; b < skiers.Count; b++)
                    {
                        Skier sa = skiers[a], sb = skiers[b];
                        // both moving (past the glide's begin): over the glide (the gate) and the first 10 m of the run (reported: a faster
                        // skier on a near lane passes a slower one there, as anywhere on a run)
                        if (sa.S < sa.Path.Begin || sb.S < sb.Path.Begin || sa.S > 10f || sb.S > 10f)
                            continue;
                        bool glide = sa.S <= sa.Path.SStart && sb.S <= sb.Path.SStart;
                        float d = math.distance(SkiCarrierRules.Point(ref spine, sa.Line, sa.Path, sa.S), SkiCarrierRules.Point(ref spine, sb.Line, sb.Path, sb.S));
                        if (glide) worst = math.min(worst, d); else onRun = math.min(onRun, d);
                    }
            }
            return worst;
        }

        private static void Unload()
        {
            const string W = "people/UNLOAD";
            float fixedMin = UnloadRun(out float jump, out float onRun);
            s_Check(fixedMin >= 1f, W, $"two skiers of one cabin {fixedMin:F2} m apart over the glide");
            s_Check(jump < 0.05f, W, $"the glide's end jumps {jump:F3} m at the entry");
            s_Check(SkiCarrierRules.UnloadStartS(10f, 0) == 10f && SkiCarrierRules.UnloadStartS(10f, 3) == 10f - 3f * SkiCarrierRules.UnloadGapM &&
                    SkiCarrierRules.UnloadStartS(10f, 1000) == 10f - SkiCarrierRules.UnloadSlotsMax * SkiCarrierRules.UnloadGapM &&
                    SkiCarrierRules.UnloadStartS(10f, -2) == 10f, W, "UnloadStartS");
            Report.Add($"UNLOAD a cabin of 8: nearest pair of moving skiers {fixedMin:F2} m over the glide, {onRun:F2} m over the first 10 m of the run (overtaking), entry jump {jump:F3} m");
        }

        // ================================================================ LOAD

        /// <summary>A fixed-grip loop in the station frame: the up lane at x = -1.8 from the bullwheel (center z 0.2) toward -z for
        /// <paramref name="lane"/> m, the top's turn, the down lane at x = +1.8 back, the bullwheel's back half.</summary>
        private static void FgLoop(double s, float lane, out float3 p, out float3 t)
        {
            const float R = 1.8f, Cz = 0.2f;
            double arc = Math.PI * R, len = 2.0 * lane + 2.0 * arc;
            s -= Math.Floor(s / len) * len;
            if (s < lane)
            {
                p = new float3(-R, 0f, Cz - (float)s);
                t = new float3(0f, 0f, -1f);
                return;
            }
            s -= lane;
            if (s < arc)
            {
                // the top's turn around (0, Cz - lane): from x -R to +R
                float a = (float)(s / R);
                p = new float3(-R * math.cos(a), 0f, Cz - lane - R * math.sin(a));
                t = new float3(math.sin(a), 0f, -math.cos(a));
                return;
            }
            s -= arc;
            if (s < lane)
            {
                p = new float3(R, 0f, Cz - lane + (float)s);
                t = new float3(0f, 0f, 1f);
                return;
            }
            s -= lane;
            // the bullwheel's back half: from x +R over z > Cz back to x -R
            float b = (float)(s / R);
            p = new float3(R * math.cos(b), 0f, Cz + R * math.sin(b));
            t = new float3(-math.sin(b), 0f, math.cos(b));
        }

        private static void Load()
        {
            const string W = "people/LOAD";
            float2 up = new float2(0f, -1f), origin = float2.zero;
            int oldBack = 0, phases = 64;
            float worst = 0f, worstDeg = 0f;
            foreach (float lane in new[] { 300f, 1000f, 1800f })
            {
                double len = 2.0 * lane + 2.0 * Math.PI * 1.8;
                for (int ph = 0; ph < phases; ph++)
                {
                    double shift = len / 256.0 * ph / phases;
                    SkiLiftDayRules.LoopSampler sample = (double s, out float3 p, out float3 t) => FgLoop(s + shift, lane, out p, out t);
                    bool ok = SkiLiftDayRules.FindLoadPoint(len, 256, origin, up, sample, out double at);
                    s_Check(ok, W, "no load point");
                    sample(at, out float3 lp, out float3 lt);
                    worst = math.max(worst, math.distance(lp.xz, new float2(-1.8f, 0f)));
                    worstDeg = math.max(worstDeg, math.degrees(math.acos(math.clamp(math.dot(math.normalize(lt.xz), up), -1f, 1f))));
                    // the old rule: any sample traveling toward the top, nearest the origin
                    double best = double.MaxValue;
                    float3 oldP = default;
                    for (int i = 0; i < 256; i++)
                    {
                        sample(len * i / 256, out float3 p, out float3 t);
                        if (math.dot(t.xz, up) <= 0f)
                            continue;
                        double d = math.distancesq(p.xz, origin);
                        if (d < best)
                        {
                            best = d;
                            oldP = p;
                        }
                    }
                    if (oldP.z > 0.3f)
                        oldBack++;
                }
            }
            s_Check(worst <= 0.1f && worstDeg <= 1f, W, $"the load point {worst:F3} m off the up lane beside the origin, travel {worstDeg:F2} deg off uphill");
            s_Check(oldBack > 0, W, "the old rule never picks the back of the bullwheel (the replay lost the fault)");
            s_Check(SkiLiftDayRules.LoadCandidate(new float2(0f, -2f), up) && !SkiLiftDayRules.LoadCandidate(new float2(1f, -1f), up) &&
                    !SkiLiftDayRules.LoadCandidate(float2.zero, up), W, "LoadCandidate");
            quaternion q = quaternion.RotateY(0.5f);
            s_Check(!SkiLiftDayRules.AnchorMoves(new float3(1f, 2f, 3f), q, new float3(1.2f, 2f, 3f), q) &&
                    SkiLiftDayRules.AnchorMoves(new float3(1f, 2f, 3f), q, new float3(1.3f, 2f, 3f), q) &&
                    SkiLiftDayRules.AnchorMoves(float3.zero, q, float3.zero, quaternion.RotateY(0.5f + math.radians(5f))) &&
                    !SkiLiftDayRules.AnchorMoves(float3.zero, q, float3.zero, quaternion.RotateY(0.5f + math.radians(1f))), W, "AnchorMoves");
            Report.Add($"LOAD fixed-grip loops (300, 1000, 1800 m) x {phases} phases: load point within {worst:F3} m, {worstDeg:F2} deg; " +
                       $"the old rule on the bullwheel's back in {oldBack} of {3 * phases}");
        }

        // ================================================================ POSE

        private static void Pose()
        {
            const string W = "people/POSE";
            var counts = new int[RiderGearRules.StanceVariants];
            for (int i = 0; i < 30000; i++)
            {
                int v = RiderGearRules.StanceVariant(i, 1 + (i % 3));
                s_Check(v >= 0 && v < RiderGearRules.StanceVariants, W, "variant out of range " + v);
                if (v >= 0 && v < counts.Length)
                    counts[v]++;
            }
            foreach (int c in counts)
                s_Check(c > 9000 && c < 11000, W, "variant share " + c + " of 30000");
            s_Check(RiderGearRules.StancePinOffset(1) == 0f && RiderGearRules.StancePinOffset(0) < 0f && RiderGearRules.StancePinOffset(2) > 0f &&
                    math.abs(RiderGearRules.SquatPinT * 357f - 42.1f) < 0.2f && math.abs(RiderGearRules.SquatVariantT * 357f - 1f) < 0.01f, W, "the pins");
            for (int v = 0; v < 3; v++)
            {
                float3 h = RiderGearRules.StanceHand(v);
                s_Check(h.y > 0.85f && h.y < 1.0f && h.z > 0.15f && h.z < 0.32f, W, $"variant {v} hands not at the hips: {h}");
            }
            // the grips land at the hands; the tips keep their margin on slopes and rolls
            float worstGrip = 0f, worstTip = float.MaxValue, worstBack = float.MaxValue;
            for (int v = 0; v < 3; v++)
            {
                float3 hand = RiderGearRules.StanceHand(v);
                for (float slope = 0f; slope <= 35f; slope += 5f)
                    for (float roll = -32f; roll <= 32f; roll += 8f)
                    {
                        float sl = math.radians(slope);
                        float3 normal = math.normalize(new float3(0f, math.cos(sl), math.sin(sl)));   // the snow falls toward +z (downhill = forward)
                        float pitch = SkiCarrierRules.BodySlopeShare * sl + math.radians(SkiCarrierRules.ForwardTiltDeg);
                        quaternion body = math.mul(quaternion.RotateZ(math.radians(roll)), quaternion.RotateX(pitch));
                        float counter = RiderGearRules.PoleCounterRad(body, normal, pitch, RiderGearRules.TipMarginM, hand);
                        RiderGearRules.CounterPose(float3.zero, body, counter, hand, out float3 at, out quaternion rot);
                        float3 grip = at + math.mul(rot, RiderGearRules.PoleHand), want = math.mul(body, hand);
                        worstGrip = math.max(worstGrip, math.distance(grip, want));
                        if (counter > 0f)
                            worstTip = math.min(worstTip, RiderGearRules.TipClearance(body, normal, counter, hand));
                        if (roll == 0f)
                            worstBack = math.min(worstBack, RiderGearRules.ShaftBackDeg(rot));
                    }
            }
            s_Check(worstGrip < 1e-4f, W, $"the grips {worstGrip:F5} m off the hands");
            s_Check(worstTip >= RiderGearRules.TipMarginM - 1e-3f, W, $"a tip {worstTip:F3} m over the snow (margin {RiderGearRules.TipMarginM})");
            s_Check(worstBack > 0f, W, $"a shaft points forward ({worstBack:F1} deg back of plumb)");
            Report.Add($"POSE variants {counts[0]}/{counts[1]}/{counts[2]} of 30000; grips on the hands within {worstGrip:E1} m; tips at least {worstTip:F3} m " +
                       $"over the snow; shafts at least {worstBack:F1} deg back");
        }

        // ================================================================ HOURS

        private static void Hours()
        {
            const string W = "people/HOURS";
            s_Check(SkiDayRules.LiftsOpenHour == 9.0 && SkiLiftDayRules.IntakeStartHour == 8.5 && LiftHoursRules.SpinUpHour == 8.5 &&
                    SkiDayRules.RushEventHour == 9.5 && SkiResortDayRules.LiftsOpenHour == SkiDayRules.LiftsOpenHour, W,
                    "the first chair at 09:00, the intake and spin-up at 08:30, the rush check at 09:30, the ledger's copy");
        }

        // ================================================================ CARRY

        private static void Carry()
        {
            const string W = "people/CARRY";
            float worstPlan = 0f, worstPitch = 0f, worstSide = float.MaxValue, worstBoard = 0f;
            for (int k = 0; k < 16; k++)
            {
                float a = k * math.PI / 8f;
                float2 h = new float2(math.sin(a), math.cos(a));
                quaternion body = quaternion.LookRotationSafe(new float3(h.x, 0f, h.y), math.up());   // the job's Walk: the carrier = the body
                quaternion gear = math.mul(body, BootWalkRules.CarryRotation(false, 0f));
                float3 axis = math.mul(gear, new float3(0f, 0f, 1f)), top = math.mul(gear, new float3(0f, 1f, 0f));
                float3 right = math.mul(body, new float3(1f, 0f, 0f));
                float plan = math.degrees(math.acos(math.clamp(math.dot(math.normalizesafe(axis.xz), h), -1f, 1f)));
                worstPlan = math.max(worstPlan, plan);
                worstPitch = math.max(worstPitch, math.abs(math.degrees(math.asin(-axis.y)) - BootWalkRules.SkisCarryPitchDeg));
                worstSide = math.min(worstSide, math.dot(top, right));
                float3 mid = math.mul(body, BootWalkRules.SkisCarryOffset);
                s_Check(math.dot(mid, right) > 0.1f, W, $"heading {k}: the pair's middle not over the right shoulder");
                foreach (byte role in new[] { SkiCarrierRules.BoardRegular, SkiCarrierRules.BoardGoofy })
                {
                    quaternion bg = math.mul(body, BootWalkRules.CarryRotation(true, SkiCarrierRules.BoardMeshYawRad(role, SkiCarrierRules.BoardMeshFlip)));
                    float3 bAxis = math.mul(bg, new float3(0f, 0f, 1f));
                    // a board is symmetric nose to tail: along the walk either way
                    worstBoard = math.max(worstBoard, math.degrees(math.acos(math.clamp(math.abs(math.dot(math.normalizesafe(bAxis.xz), h)), 0f, 1f))));
                }
            }
            s_Check(worstPlan < 0.1f && worstPitch < 0.1f, W, $"the carried pair off the walk by {worstPlan:F3} deg in plan, its pitch off by {worstPitch:F3} deg");
            s_Check(worstSide > 0.95f, W, $"the pair's top sheet not to the walker's right ({worstSide:F3})");
            s_Check(worstBoard < 0.1f, W, $"a carried board off the walk by {worstBoard:F3} deg in plan");
            string job = Read("mod/SkiResortMod/Systems/SkiCarrierSystem.cs", W), walk = Read("mod/SkiResortMod/Systems/SkiCarrierSystem.BootWalk.cs", W),
                   riders = Read("mod/SkiResortMod/Systems/SkiRiderSystem.cs", W), mesh = Read("assets/blender/skier_gear.py", W);
            if (job != null)
            {
                int at = job.IndexOf("private void Walk(ref CarrierState c)", StringComparison.Ordinal);
                int end = at < 0 ? -1 : job.IndexOf("c.S = s;", at, StringComparison.Ordinal);
                string body = at >= 0 && end > at ? job.Substring(at, end - at) : "";
                s_Check(body.Contains("quaternion rot = quaternion.LookRotationSafe(new float3(heading.x, 0f, heading.y), math.up());") &&
                        body.Contains("Write(c.Carrier, pos, rot);") && body.Contains("Write(c.Gear, pos + math.mul(rot, off), math.mul(rot, carry));"), W,
                        "the walk no longer writes the carrier at the heading and the gear at carrier x CarryRotation (the frame this gate models)");
            }
            if (walk != null)
                s_Check(walk.Contains("m_Riders.HandOff(creature, carrier, float3.zero, ActivityType.Standing)"), W, "the walker's seat offset changed");
            if (riders != null)
                s_Check(Regex.Matches(riders, @"new Relative \{ m_Position = offset, m_Rotation = turn").Count >= 2 &&
                        riders.Contains("=> Hand(r, vehicle, offset, activity, quaternion.identity);") && riders.Contains("Hand(r, vehicle, offset, activity);"), W,
                        "Hand / Board no longer seat a rider with an identity Relative (the walker's body = the carrier's heading)");
            if (mesh != null)
                s_Check(mesh.Contains("long axis on CS2 +Z"), W, "skier_gear.py no longer states the meshes' +z long axis");
            CarryMeshAxis(W);
            Report.Add($"CARRY 16 headings: the pair along the walk within {worstPlan:F4} deg, nose down {BootWalkRules.SkisCarryPitchDeg:F0} deg, " +
                       $"top sheet to the right ({worstSide:F3}), a board along the walk within {worstBoard:F4} deg");
        }

        /// <summary>CARRY-MESH (the sideways carry): the IMPORTED carry bundle's long axis, from its mesh prefab's bounds in
        /// gamedata-mirror (not the authoring script's word), is mesh +z with the nose at +z (the boot point sits 0.45 L from the tail, so
        /// the tip side is the longer one), and CarryRotation puts that axis along the walk, nose ahead and down: the intended pose is
        /// along the walk on the right shoulder, not across it.</summary>
        private static void CarryMeshAxis(string w)
        {
            string mesh = Read("gamedata-mirror/ImportedData/c030ee3ff256df91/SkiSkierSkisCarryA/SkiSkierSkisCarryA Mesh_59d02518dc363e81f1ebfdbbc347d6e5.Prefab", w);
            string prefab = Read("gamedata-mirror/ImportedData/SkiSkierSkisCarry/SkiSkierSkisCarry.Prefab", w);
            string cid = Read("gamedata-mirror/ImportedData/c030ee3ff256df91/SkiSkierSkisCarryA/SkiSkierSkisCarryA Mesh_59d02518dc363e81f1ebfdbbc347d6e5.Prefab.cid", w);
            if (mesh == null || prefab == null || cid == null)
                return;
            s_Check(prefab.Contains("CID:" + cid.Trim()), w, "SkiSkierSkisCarry no longer uses the SkiSkierSkisCarryA LOD0 mesh this gate reads");
            Match b = Regex.Match(mesh, "\"m_Bounds\"[^{]*\\{[^{]*\"min\"[^{]*\\{[^}]*\"x\":\\s*([-0-9.eE]+),\\s*\"y\":\\s*([-0-9.eE]+),\\s*\"z\":\\s*([-0-9.eE]+)[^}]*\\}" +
                                         "[^{]*\"max\"[^{]*\\{[^}]*\"x\":\\s*([-0-9.eE]+),\\s*\"y\":\\s*([-0-9.eE]+),\\s*\"z\":\\s*([-0-9.eE]+)");
            if (!s_Check(b.Success, w, "the carry mesh prefab has no readable m_Bounds"))
                return;
            float V(int g) => float.Parse(b.Groups[g].Value, System.Globalization.CultureInfo.InvariantCulture);
            float3 min = new float3(V(1), V(2), V(3)), max = new float3(V(4), V(5), V(6)), size = max - min;
            s_Check(size.z > 1.5f && size.z > 8f * size.x && size.z > 8f * size.y, w,
                    $"the imported carry bundle's long axis is not mesh z (size {size.x:F3} x {size.y:F3} x {size.z:F3} m)");
            s_Check(max.z > -min.z, w, $"the nose is not at mesh +z (z {min.z:F3}..{max.z:F3}: the tip side must be the longer)");
            // the nose end through the carry: ahead of the walker and below the tail, along the walk in plan
            quaternion r = BootWalkRules.CarryRotation(false, 0f);
            float3 nose = math.mul(r, new float3(0f, 0f, max.z)), tail = math.mul(r, new float3(0f, 0f, min.z));
            float3 along = math.normalize(nose - tail);
            float plan = math.degrees(math.atan2(math.abs(along.x), along.z));
            s_Check(nose.z > 0.5f && tail.z < -0.4f && nose.y < tail.y && plan < 0.1f, w,
                    $"the carried nose is not ahead and down along the walk (nose {nose}, tail {tail}, {plan:F2} deg off in plan)");
            Report.Add($"CARRY-MESH imported bundle {size.z:F2} m along mesh z (nose +{max.z:F2}, tail {min.z:F2}); carried nose {nose.z:F2} m ahead, " +
                       $"{tail.y - nose.y:F2} m below the tail, {plan:F2} deg off the walk in plan");
        }

        private static string Read(string rel, string w)
        {
            string p = CatalogTests.RepoFile(rel);
            s_Check(p != null, w, rel + " not found");
            return p != null ? File.ReadAllText(p, Encoding.UTF8).Replace("\r\n", "\n") : null;
        }
    }
}
