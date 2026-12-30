// The trail tool warns when a stroke or a pending trail crosses the lot of one of our resort buildings
// (TrailLotRules; TrailTooltipSystem "Crosses the lot of <building>"). A warning, never a refusal.
//   TB-LOT1  a trail through a lodge lot crosses it (first 0, count 1); one that passes clear of it does not
//   TB-LOT2  the edge grace: a corridor reaching under LotGraceM into the lot is no crossing; more is; a spine inside always is
//   TB-LOT3  a turned lot is tested as a rectangle (a stroke past the corner of a 45 degree lot inside its bounds box is clear)
//   TB-LOT4  a lift station: a trail that starts or ends at it (within StationEndM) is not warned; one that passes through it is; a lodge
//            at a trail's start still counts
//   TB-LOT5  the first lot is the one the stroke reaches first from its start, whatever the list order; count = every lot crossed
//   TB-LOT6  the pieces of a pending trail: a lot two pieces cross counts once, the first piece decides the name; StationEndM equals
//            TrailEditRules.SnapLiftM; null and empty inputs cross nothing
//   TB-LOT7  TrailLotKinds.Warns: every top-level building kind of ours, no net, carrier or run kind
//   TB-LOT8  the cost of a readout: a 970 m trail against 200 lots, timed in the host (the draw budget is about 0.5 ms a frame)
//   TB-LOT9  the wiring: the readout marks its lots, a stroke start reads them, the tooltip shows LOT / LOT_MORE only while Create may go,
//            the texts carry their placeholders
//   TB-LOT10 the Welcome Sign's lot names the sign ("Crosses the lot of the Welcome Sign"), never its custom name (the resort's)
//   TB-JN1/2 the join prompt only on an end that meets a trail (EndJoins); a press on or past an end draws on (EndDrawsOn, PastEnd)

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>A lot of lotSize cells at (x, z), turned by deg about the vertical (the plan's right axis rotated).</summary>
        private static TrailLot Lot(float x, float z, int cx, int cz, bool station = false, float deg = 0f)
        {
            float r = math.radians(deg);
            float2 right = new float2(math.cos(r), -math.sin(r));
            float2 fwd = new float2(-right.y, right.x);
            return TrailLot.Of(new float2(x, z), right, fwd, new int2(cx, cz), station);
        }

        private static void TrailLotTests()
        {
            // a 30 m wide trail down the z axis from z 400 to z -400
            TrailShape down = TrailRules.Line(new float2(0f, 400f), new float2(0f, -400f), 30f);
            var lodge = new List<TrailLot> { Lot(0f, 0f, 5, 5) };   // 40 x 40 m, half 20
            int k = TrailLotRules.FirstCrossed(down, lodge, out int n);
            Check(k == 0 && n == 1, "TB-LOT1", $"a trail through a lodge lot: first {k}, count {n}");
            k = TrailLotRules.FirstCrossed(down, new List<TrailLot> { Lot(60f, 0f, 5, 5) }, out n);
            Check(k == -1 && n == 0, "TB-LOT1", $"a lot 25 m clear of the corridor reads crossed ({k}, {n})");

            // TB-LOT2: the lot's edge at x 20; half width 15, grace 2: the spine at x 34 reaches 1 m in (no), at x 31 4 m in (yes)
            TrailShape at34 = TrailRules.Line(new float2(-34f, 400f), new float2(-34f, -400f), 30f);
            TrailShape at31 = TrailRules.Line(new float2(-31f, 400f), new float2(-31f, -400f), 30f);
            TrailShape inside = TrailRules.Line(new float2(-19f, 400f), new float2(-19f, -400f), 10f);   // narrow, spine inside the lot
            Check(TrailLotRules.FirstCrossed(at34, lodge, out _) == -1 && TrailLotRules.FirstCrossed(at31, lodge, out _) == 0 &&
                  TrailLotRules.FirstCrossed(inside, lodge, out _) == 0, "TB-LOT2", "the edge grace is off (1 m in warns, 4 m in or a spine inside does not)");
            Check(TrailLotRules.Crosses(lodge[0], new float2(-50f, 0f), new float2(50f, 0f), 0f) &&
                  Math.Abs(TrailLotRules.SegmentDistance(lodge[0], new float2(-30f, -50f), new float2(-30f, 50f)) - 10f) < 1e-4f &&
                  Math.Abs(TrailLotRules.SegmentDistance(lodge[0], new float2(30f, 30f), new float2(60f, 60f)) - math.sqrt(200f)) < 1e-3f &&
                  TrailLotRules.PointDistance(lodge[0], new float2(5f, 5f)) == 0f, "TB-LOT2", "the segment / point distances are off");

            // TB-LOT3: a 45 degree lot (half 20) at the origin: its corner points along +x at 28.3 m; its bounds box reaches x 28.3, z 28.3.
            // Strokes 26 m off its center along either axis pass over the corner tip: the spine enters the lot.
            var turned = new List<TrailLot> { Lot(0f, 0f, 5, 5, false, 45f) };
            TrailShape nearCorner = TrailRules.Line(new float2(26f, 400f), new float2(26f, -400f), 10f);   // the corner tip at 28.3: 2.3 m in, under the grace + 5
            TrailShape pastBox = TrailRules.Line(new float2(-400f, 26f), new float2(400f, 26f), 10f);      // the same on the other axis
            TrailShape clearCorner = TrailRules.Line(new float2(20f, 400f), new float2(60f, -400f), 4f);   // a diagonal that misses the turned square
            int kc = TrailLotRules.FirstCrossed(nearCorner, turned, out _), kp = TrailLotRules.FirstCrossed(pastBox, turned, out _);
            float dClear = TrailLotRules.SegmentDistance(turned[0], new float2(20f, 400f), new float2(60f, -400f));
            Check(kc == 0 && kp == 0, "TB-LOT3", $"a stroke over the turned lot's corner is clear ({kc}, {kp})");
            var turnedSmall = new List<TrailLot> { Lot(0f, 0f, 2, 2, false, 45f) };   // half 8: the corner at 11.3 m; the bounds box to 11.3
            TrailShape boxOnly = TrailRules.Line(new float2(10f, 10f + 400f), new float2(10f, 10f - 1f), 4f);   // ends at (10, 9): inside the bounds box
            float dBox = TrailLotRules.SegmentDistance(turnedSmall[0], new float2(10f, 410f), new float2(10f, 9f));
            Check(TrailLotRules.FirstCrossed(boxOnly, turnedSmall, out _) == -1 && dBox > 5f && dClear > 0f, "TB-LOT3",
                  $"a stroke in the turned lot's bounds box but off the lot reads crossed (distance {dBox:F2} m)");

            // TB-LOT4: lift stations
            var station = new List<TrailLot> { Lot(0f, 400f, 4, 6, true) };     // the top station at the stroke's start
            var bottom = new List<TrailLot> { Lot(0f, -420f, 4, 6, true) };     // the bottom station at the stroke's end (its lot holds the end)
            var midway = new List<TrailLot> { Lot(0f, 0f, 4, 6, true) };        // a station the trail runs through
            var lodgeAtTop = new List<TrailLot> { Lot(0f, 400f, 4, 6, false) };
            Check(TrailLotRules.FirstCrossed(down, station, out _) == -1 && TrailLotRules.FirstCrossed(down, bottom, out _) == -1, "TB-LOT4",
                  "a trail that starts or ends at a lift station is warned about it");
            Check(TrailLotRules.FirstCrossed(down, midway, out _) == 0, "TB-LOT4", "a trail through a lift station it does not start or end at is not warned");
            Check(TrailLotRules.FirstCrossed(down, lodgeAtTop, out _) == 0, "TB-LOT4", "a lodge at the trail's start is exempt like a station");

            // TB-LOT5: the order along the stroke
            var two = new List<TrailLot> { Lot(0f, -200f, 4, 4), Lot(10f, 200f, 4, 4), Lot(500f, 0f, 4, 4) };
            k = TrailLotRules.FirstCrossed(down, two, out n);
            Check(k == 1 && n == 2, "TB-LOT5", $"the stroke from z 400 reaches the lot at z 200 first: first {k}, count {n}");
            TrailShape up = TrailRules.Line(new float2(0f, -400f), new float2(0f, 400f), 30f);
            k = TrailLotRules.FirstCrossed(up, two, out n);
            Check(k == 0 && n == 2, "TB-LOT5", $"drawn uphill the lot at z -200 comes first: first {k}, count {n}");

            // TB-LOT6: pieces, constants, junk
            TrailShape upper = TrailRules.Line(new float2(0f, 400f), new float2(0f, 100f), 30f);
            TrailShape lower = TrailRules.Line(new float2(0f, 90f), new float2(0f, -400f), 30f);
            var lots = new List<TrailLot> { Lot(0f, -200f, 4, 4), Lot(0f, 100f, 4, 4) };   // the second straddles both pieces' ends
            k = TrailLotRules.FirstCrossed(new List<TrailShape> { upper, lower }, lots, out n);
            Check(k == 1 && n == 2, "TB-LOT6", $"two pieces: the lot both cross counts once, the first piece names it: first {k}, count {n}");
            Check(TrailLotRules.StationEndM == TrailEditRules.SnapLiftM, "TB-LOT6",
                  $"StationEndM {TrailLotRules.StationEndM} != TrailEditRules.SnapLiftM {TrailEditRules.SnapLiftM}");
            Check(TrailLotRules.FirstCrossed((TrailShape)null, lodge, out n) == -1 && n == 0 &&
                  TrailLotRules.FirstCrossed(down, new List<TrailLot>(), out n) == -1 && n == 0 &&
                  TrailLotRules.FirstCrossed(down, null, out n) == -1 && TrailLotRules.FirstCrossed(new TrailShape(1), lodge, out n) == -1 &&
                  TrailLotRules.FirstCrossed(new List<TrailShape> { null, down }, lodge, out n) == 0 && n == 1, "TB-LOT6", "the junk inputs");

            // TB-LOT7: the kinds
            Check(TrailLotKinds.Warns(CatalogKind.Station) && TrailLotKinds.Warns(CatalogKind.Lodge) && TrailLotKinds.Warns(CatalogKind.School) &&
                  TrailLotKinds.Warns(CatalogKind.Patrol) && TrailLotKinds.Warns(CatalogKind.Depot) && TrailLotKinds.Warns(CatalogKind.Sign) &&
                  TrailLotKinds.Warns(CatalogKind.Operations) && TrailLotKinds.Warns(CatalogKind.Cannon) &&
                  !TrailLotKinds.Warns(CatalogKind.Line) && !TrailLotKinds.Warns(CatalogKind.Carrier) && !TrailLotKinds.Warns(CatalogKind.Marker) &&
                  !TrailLotKinds.Warns(CatalogKind.Run) && !TrailLotKinds.Warns(CatalogKind.Fence) && !TrailLotKinds.Warns(CatalogKind.Grip) &&
                  !TrailLotKinds.Warns(CatalogKind.Shed), "TB-LOT7", "the warned kinds are not exactly our top-level buildings");

            // TB-LOT8: a readout's cost. A 900 m curving trail, 200 lots: 190 spread over 4 km, 10 along the trail.
            var raw = new List<float3>();
            for (int s = 0; s <= 168; s++)
                raw.Add(new float3(60f * (float)Math.Sin(s * 0.05f), -5.4f * s, 30f));
            TrailShape curve = TrailRules.Smooth(raw);
            var many = new List<TrailLot>();
            var rng = new Unity.Mathematics.Random(163);
            for (int s = 0; s < 190; s++)
                many.Add(Lot(rng.NextFloat(-2000f, 2000f), rng.NextFloat(-2000f, 2000f), rng.NextInt(2, 10), rng.NextInt(2, 10), s % 7 == 0, rng.NextFloat(0f, 90f)));
            for (int s = 0; s < 10; s++)
                many.Add(Lot(60f * (float)Math.Sin(s * 16 * 0.05f) + 10f, -5.4f * s * 16, 4, 4, false, 20f));
            TrailLotRules.FirstCrossed(curve, many, out int warm);   // JIT
            const int Reps = 200;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int sum = 0;
            for (int r = 0; r < Reps; r++)
            {
                TrailLotRules.FirstCrossed(curve, many, out int c);
                sum += c;
            }
            double ms = sw.Elapsed.TotalMilliseconds / Reps;
            Check(warm > 0 && sum == warm * Reps, "TB-LOT8", $"the timed calls disagree ({warm} lots, sum {sum})");
            // a loose bound (CI runners share their cores): a readout runs every 6th frame of a drag, so even 0.25 ms is 0.04 ms a frame
            Check(ms < 0.25, "TB-LOT8", $"one readout's lot test costs {ms:F3} ms (want under 0.25 ms; the draw budget is about 0.5 ms a frame)");
            Console.WriteLine($"INFO TB-LOT8 lot test of a {TrailRules.LengthM(curve):F0} m trail ({curve.Count} points) against {many.Count} lots: " +
                              $"{ms * 1000.0:F1} us a readout, {warm} crossed (host, .NET 8)");

            // TB-LOT9: the wiring and the texts
            string root = FindRepoRoot();
            string sys = Path.Combine(root, "mod", "SkiResortMod", "Systems");
            string tool = File.ReadAllText(Path.Combine(sys, "TrailStrokeToolSystem.cs"));
            string pend = File.ReadAllText(Path.Combine(sys, "TrailStrokeToolSystem.Pending.cs"));
            string lotsCs = File.ReadAllText(Path.Combine(sys, "TrailStrokeToolSystem.Lots.cs"));
            string tip = File.ReadAllText(Path.Combine(sys, "TrailTooltipSystem.cs"));
            string loc = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "LocaleEN.cs"));
            Check(tool.Contains("LotsOf(live, shape);") && tool.Contains("RefreshLots(\"stroke start\");") && tool.Contains("ForgetLots();") &&
                  pend.Contains("PendingLots(PendingLive, preview);"), "TB-LOT9", "the readout or the stroke start lost the lot pass");
            Check(lotsCs.Contains("TrailLotKinds.Warns(n.Kind)") && lotsCs.Contains("ComponentType.ReadOnly<Owner>()") &&
                  lotsCs.Contains("TrailLot.Of(t.m_Position.xz, right.xz, fwd.xz, bd.m_LotSize, lp.Station)"), "TB-LOT9",
                  "the lot scan does not read our top-level buildings' BuildingData lots");
            Check(tip.Contains("if (live.LotCount > 0 && live.Refusal == null)") && tip.Contains("Prefix + \"LOT_MORE\"") && tip.Contains("Prefix + \"LOT\"") &&
                  tip.Contains("color = TooltipColor.Warning }") && tip.Contains("\"Assets.NAME[\" + live.LotPrefab + \"]\""), "TB-LOT9",
                  "the tooltip does not show the lot line as a warning while Create may go");
            Match lot = Regex.Match(loc, "\"SkiResort\\.Trail\\.LOT\", \"([^\"]*)\""), more = Regex.Match(loc, "\"SkiResort\\.Trail\\.LOT_MORE\", \"([^\"]*)\"");
            Check(lot.Success && lot.Groups[1].Value.Contains("{NAME}") && more.Success && more.Groups[1].Value.Contains("{NAME}") &&
                  more.Groups[1].Value.Contains("{N}") && !lot.Groups[1].Value.Contains("—"), "TB-LOT9", "LOT / LOT_MORE lack their placeholders");

            // TB-LOT10: the Welcome Sign's lot names the sign, never its custom name (the resort's, which reads as the mountain)
            Check(TrailLotKinds.NamedAsSign(CatalogKind.Sign) && !TrailLotKinds.NamedAsSign(CatalogKind.Lodge) &&
                  !TrailLotKinds.NamedAsSign(CatalogKind.Station) && !TrailLotKinds.NamedAsSign(CatalogKind.School), "TB-LOT10",
                  "NamedAsSign: only the Welcome Sign is named as the sign");
            Check(TrailLotKinds.LotKey(true, 1) == "LOT_SIGN" && TrailLotKinds.LotKey(true, 3) == "LOT_SIGN_MORE" &&
                  TrailLotKinds.LotKey(false, 1) == "LOT" && TrailLotKinds.LotKey(false, 2) == "LOT_MORE", "TB-LOT10", "LotKey picks the wrong line");
            Match sign = Regex.Match(loc, "\"SkiResort\\.Trail\\.LOT_SIGN\", \"([^\"]*)\""), signMore = Regex.Match(loc, "\"SkiResort\\.Trail\\.LOT_SIGN_MORE\", \"([^\"]*)\"");
            Check(sign.Success && sign.Groups[1].Value == "The trail crosses the lot of the Welcome Sign" && signMore.Success &&
                  signMore.Groups[1].Value == "The trail crosses the lot of the Welcome Sign and {N} more", "TB-LOT10", "LOT_SIGN / LOT_SIGN_MORE texts are off");
            Check(lotsCs.Contains("Sign = TrailLotKinds.NamedAsSign(n.Kind)") && lotsCs.Contains("live.LotSign = hit && m_LotSigns[k];") &&
                  lotsCs.Contains("m_LotSigns.Add(lp.Sign);") && tip.Contains("if (live.LotSign)") &&
                  tip.Contains("Prefix + TrailLotKinds.LotKey(true, live.LotCount)"), "TB-LOT10",
                  "the Welcome Sign's lot line is not wired (the scan marks it, the tooltip names the sign)");

            // TB-JN1: "Shift+click joins the trail it meets" only on an end that meets a trail to join (TrailEditRules.EndJoins)
            SnapPoint none = SnapPoint.None(float2.zero);
            SnapPoint atEnd = new SnapPoint { Kind = SnapKind.TrailEnd, Target = 1 }, atStart = new SnapPoint { Kind = SnapKind.TrailStart, Target = 1 };
            SnapPoint onSpine = new SnapPoint { Kind = SnapKind.TrailSpine, Target = 1 }, onLift = new SnapPoint { Kind = SnapKind.LiftTop, Target = 0 };
            Check(TrailEditRules.EndJoins(atEnd, 0) && TrailEditRules.EndJoins(atStart, 7) && !TrailEditRules.EndJoins(atStart, 0) &&
                  !TrailEditRules.EndJoins(atEnd, 7) && !TrailEditRules.EndJoins(none, 0) && !TrailEditRules.EndJoins(none, 7) &&
                  !TrailEditRules.EndJoins(onSpine, 0) && !TrailEditRules.EndJoins(onLift, 7), "TB-JN1", "EndJoins: the join test is off");
            // a lone piece: its ends meet nothing; two pieces end to start: the first's end joins the second
            TrailShape lone = TrailRules.Line(new float2(0f, 0f), new float2(0f, -20f), 30f);
            TrailShape next = TrailRules.Line(new float2(0f, -20f), new float2(0f, -300f), 30f);
            var alone = new List<TrailShape> { lone };
            var pair = new List<TrailShape> { lone, next };
            Check(!TrailEditRules.EndJoins(TrailEditRules.SnapToTrail(lone.Pos[0], alone, 0, false), 0) &&
                  !TrailEditRules.EndJoins(TrailEditRules.SnapToTrail(lone.Pos[lone.Count - 1], alone, 0, false), lone.Count - 1) &&
                  TrailEditRules.EndJoins(TrailEditRules.SnapToTrail(lone.Pos[lone.Count - 1], pair, 0, false), lone.Count - 1), "TB-JN1",
                  "a lone stroke's end offers a join, or a piece ending on another's start does not");
            Check(tool.Contains("bool chain = TrailEditRules.EndJoins(other, k);") && pend.Contains("bool chain = TrailEditRules.EndJoins(other, k);") &&
                  tip.Split("(m_Tool.HoverEndJoins() ? \"PROMPT_END\" : null)").Length == 2 && tip.Contains("(m_Tool.HoverEndJoins() ? \"PROMPT_END\" : \"PROMPT_END_MOVE\")"), "TB-JN1",
                  "the click or the prompt does not read EndJoins (both pending and built ends)");

            // TB-JN2: going on from the end of a trail never bends it: an end draws on, an inner node drags, Alt drags an end
            Check(TrailEditRules.EndDrawsOn(0, 5, false) && TrailEditRules.EndDrawsOn(4, 5, false) && !TrailEditRules.EndDrawsOn(2, 5, false) &&
                  !TrailEditRules.EndDrawsOn(0, 5, true) && !TrailEditRules.EndDrawsOn(4, 5, true), "TB-JN2", "EndDrawsOn: a plain press on an end must draw on");
            int last = next.Count - 1;
            float2 wall = TrailEditRules.EdgePoint(next, last, true), on = new float2(0f, -1f);
            Check(!TrailEditRules.PastEnd(next, last, wall) && !TrailEditRules.PastEnd(next, last, wall + 2f * on) && TrailEditRules.PastEnd(next, last, wall + 4f * on) &&
                  TrailEditRules.PastEnd(next, 0, next.Pos[0] - 4f * on) && !TrailEditRules.PastEnd(next, 0, next.Pos[0] + 4f * on) &&
                  !TrailEditRules.PastEnd(null, 0, on), "TB-JN2", "PastEnd: beyond the end no wall handle, on the dot and beside the trail it stays");
            Check(CtSrc("TrailStrokeToolSystem.Direct.cs").Contains("HoverBuiltEnd ? TrailPressOn.PickedEnd : TrailPressOn.PickedNode") && tool.Contains("TrailEditRules.EndDrawsOn(HoverNode, s.Count, false)") &&
                  pend.Contains("TrailEditRules.EndDrawsOn(HoverNode, m_Pending[HoverPiece].Count, false)") && tool.Contains("TrailEditRules.PastEnd(s, k, m_Cursor)"),
                  "TB-JN2", "a press on a built or a pending end does not read the one rule");
        }
    }
}
