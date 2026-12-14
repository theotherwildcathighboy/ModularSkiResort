// The lift tree corridor (DECISIONS 601 e, owner hand-test note 8): the pure LiftTreeCorridor rule the lift-line tool applies to every
// tree near a built section. Where-tags `trees/TC-n`.
// Pinned:
// - the corridor widths per lift type from the catalog (FG 11.4, DQ 13.6, gondola 14.56, tram 20.8 m). The gondola's carrier half
//   width 1.28 holds the skis in the 8D cabin's door holders.
// - which trees fall and which stay beside a straight FG line. The trunk edge is exact at the half width. A big crown reaching into
//   the carrier envelope falls. A small crown just outside stays.
// - round ends at a ground end.
// - the inside of a bent line and a station stub segment.
// - a tree beyond the far end of a long tram span stays.
// - degenerate inputs fell nothing.
// - TC-8 (601, T2b): a tree well under the carriers stands; under a low span or a sagging mid-span it falls; no heights = plan rule.
// - TC-9 the crown and top come from the grown sizes (adult / elderly), half the widest xz; bad sizes read 0. A conifer
//        12 m wide 8.5 m out falls (a quarter-size crown, 1.5 m, would leave it standing); CrownClearM covers the widest carrier swing.
// - TC-10 a station end's footprint: the turned bounds, the trunk and crown rule (no height exemption), the filler ring.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;
using static LiftBatch.Tolerance;

namespace LiftBatch
{
    internal static class TreeCorridorTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Tc1Widths();
            Tc2StraightFixedGrip();
            Tc3Ends();
            Tc4BentLineAndStub();
            Tc5Tram();
            Tc6Degenerate();
            Tc7FillerHole();
            Tc8Height();
            Tc9CrownFromSizes();
            Tc10Footprint();
            s_Check = null;
        }

        private static LiftTypeDef Type(string id)
        {
            for (int i = 0; i < SkiCatalog.Lifts.Count; i++)
            {
                if (SkiCatalog.Lifts[i].Id == id)
                    return SkiCatalog.Lifts[i];
            }
            throw new InvalidOperationException("no lift type " + id);
        }

        private static List<LiftTreeCorridor.Segment> Line(params float[] xz)
        {
            var line = new List<LiftTreeCorridor.Segment>();
            for (int i = 0; i + 3 < xz.Length; i += 2)
                line.Add(new LiftTreeCorridor.Segment(new float2(xz[i], xz[i + 1]), new float2(xz[i + 2], xz[i + 3])));
            return line;
        }

        private static void Tc1Widths()
        {
            const string W = "trees/TC-1";
            CheckNear(Check, 11.4, LiftTreeCorridor.WidthM(Type("fixedGrip")), 1e-4, W, "fixed grip corridor (2 x (1.8 + 0.9 + 3))");
            CheckNear(Check, 13.6, LiftTreeCorridor.WidthM(Type("detachable")), 1e-4, W, "detachable corridor (2 x (2.6 + 1.2 + 3))");
            CheckNear(Check, 14.56, LiftTreeCorridor.WidthM(Type("gondola")), 1e-4, W, "gondola corridor (2 x (3.0 + 1.28 + 3))");
            CheckNear(Check, 20.8, LiftTreeCorridor.WidthM(Type("tram")), 1e-4, W, "tram corridor (2 x (5.5 + 1.9 + 3))");
            for (int i = 0; i < SkiCatalog.Lifts.Count; i++)
            {
                LiftTypeDef d = SkiCatalog.Lifts[i];
                Check(d.CarrierHalfWidthM > 0f && d.CarrierHalfWidthM < d.GaugeHalfM + 1f, W,
                      d.Id + ": carrier half width " + d.CarrierHalfWidthM + " is positive and near its gauge " + d.GaugeHalfM);
                Check(LiftTreeCorridor.QueryReachM(d) >= LiftTreeCorridor.HalfWidthM(d), W, d.Id + ": the search reaches the trunk test");
                Check(LiftTreeCorridor.QueryReachM(d) >= LiftTreeCorridor.EnvelopeHalfM(d) + LiftTreeCorridor.MaxCrownM, W,
                      d.Id + ": the search reaches the widest crown test");
            }
        }

        private static void Tc2StraightFixedGrip()
        {
            const string W = "trees/TC-2";
            LiftTypeDef fg = Type("fixedGrip");
            var line = Line(0f, 0f, 0f, 400f);   // a 400 m FG section along +z. Half width 5.7, envelope 2.7
            // trunk test (small crown 2 m)
            Check(LiftTreeCorridor.Fells(new float2(0f, 200f), 2f, line, fg), W, "a tree under the rope falls");
            Check(LiftTreeCorridor.Fells(new float2(-1.8f, 120f), 2f, line, fg), W, "a tree on a rope lane falls");
            Check(LiftTreeCorridor.Fells(new float2(5.7f, 200f), 2f, line, fg), W, "a trunk at the half width (5.7 m) falls (inclusive)");
            Check(!LiftTreeCorridor.Fells(new float2(5.75f, 200f), 1.5f, line, fg), W, "a trunk 5.75 m out with a 1.5 m crown stays");
            Check(!LiftTreeCorridor.Fells(new float2(-12f, 50f), 3f, line, fg), W, "a tree 12 m out stays");
            // crown test: a big crown reaching into the carrier envelope (2.7 + 1.15 = 3.85 m) falls. One just short stays
            Check(LiftTreeCorridor.Fells(new float2(9f, 200f), 6f, line, fg), W, "a 6 m crown 9 m out reaches 3.0 m: falls");
            Check(LiftTreeCorridor.Fells(new float2(9f, 200f), 5.2f, line, fg), W, "a 5.2 m crown 9 m out reaches 3.8 m: falls");
            Check(!LiftTreeCorridor.Fells(new float2(9f, 200f), 5.1f, line, fg), W, "a 5.1 m crown 9 m out reaches 3.9 m: stays");
            Check(!LiftTreeCorridor.Fells(new float2(14f, 200f), 50f, line, fg), W,
                  "a crown is believed at most MaxCrownM (8 m): 14 m out reaches 6.0 m, stays");
            // the count over a grid stand: every 2 m from -20..20 x 0..400 -> the trunks within 5.7 m (x in -4..4) fall, and with a 2.5 m
            // crown the columns at +-6 too (6 - 2.5 = 3.5 <= 3.85): 7 columns
            int fell = 0, stay = 0;
            for (int x = -20; x <= 20; x += 2)
            {
                for (int z = 0; z <= 400; z += 2)
                {
                    if (LiftTreeCorridor.Fells(new float2(x, z), 2.5f, line, fg))
                        fell++;
                    else
                        stay++;
                }
            }
            // columns -6..6 (7) over the 201 rows + the round ends (z -2 / 402 are outside the stand)
            Check(fell == 7 * 201, W, "grid stand: " + fell + " fell, want " + (7 * 201) + " (7 columns x 201 rows)");
            Check(stay == 21 * 201 - fell, W, "grid stand: the rest stay (" + stay + ")");
        }

        private static void Tc3Ends()
        {
            const string W = "trees/TC-3";
            LiftTypeDef fg = Type("fixedGrip");
            var line = Line(0f, 0f, 0f, 400f);
            Check(LiftTreeCorridor.Fells(new float2(0f, 405f), 2f, line, fg), W, "5 m past a ground end, on the axis: falls (round end)");
            Check(LiftTreeCorridor.Fells(new float2(3f, -4f), 2f, line, fg), W, "5 m from the base end, off the axis: falls");
            Check(!LiftTreeCorridor.Fells(new float2(0f, 406f), 2f, line, fg), W, "6 m past the end: stays");
            Check(!LiftTreeCorridor.Fells(new float2(4.5f, 404.5f), 2f, line, fg), W, "6.4 m diagonally past the end: stays");
        }

        private static void Tc4BentLineAndStub()
        {
            const string W = "trees/TC-4";
            LiftTypeDef dq = Type("detachable");   // half width 6.8, envelope 3.8
            // a 90 deg bend at a tower (a tool line never bends this hard, but the rule must still hold). The line runs
            // base (0,0) -> tower (0,200) -> top (200,200). A station stub edge runs 12 m on from the top node
            var line = Line(0f, 0f, 0f, 200f, 200f, 200f);
            line.Add(new LiftTreeCorridor.Segment(new float2(200f, 200f), new float2(212f, 200f)));
            Check(LiftTreeCorridor.Fells(new float2(5f, 195f), 2f, line, dq), W, "inside the bend, 5 m from both legs: falls");
            Check(!LiftTreeCorridor.Fells(new float2(-6f, 206f), 2f, line, dq), W, "outside the bend corner, 8.5 m from the tower: stays");
            Check(LiftTreeCorridor.Fells(new float2(-4f, 204f), 2f, line, dq), W, "outside the bend corner, 5.7 m from the tower: falls");
            Check(LiftTreeCorridor.Fells(new float2(210f, 205f), 2f, line, dq), W, "beside the station stub edge: falls");
            Check(!LiftTreeCorridor.Fells(new float2(220f, 200f), 2f, line, dq), W, "8 m past the stub's end: stays");
        }

        private static void Tc5Tram()
        {
            const string W = "trees/TC-5";
            LiftTypeDef tram = Type("tram");   // half width 10.4
            var line = Line(0f, 0f, 700f, 700f);   // a 990 m diagonal span
            float2 mid = new float2(350f, 350f);
            float2 side = math.normalize(new float2(1f, -1f));
            Check(LiftTreeCorridor.Fells(mid + side * 10f, 2f, line, tram), W, "10 m beside a diagonal tram span: falls");
            Check(!LiftTreeCorridor.Fells(mid + side * 11f, 2f, line, tram), W, "11 m beside it: stays");
            Check(!LiftTreeCorridor.Fells(new float2(720f, 720f), 2f, line, tram), W, "28 m past the top along the axis: stays");
        }

        private static void Tc6Degenerate()
        {
            const string W = "trees/TC-6";
            LiftTypeDef fg = Type("fixedGrip");
            Check(!LiftTreeCorridor.Fells(new float2(0f, 0f), 2f, new List<LiftTreeCorridor.Segment>(), fg), W, "no line fells nothing");
            Check(!LiftTreeCorridor.Fells(float.NaN, 2f, 2.7f), W, "a NaN distance fells nothing");
            Check(LiftTreeCorridor.Fells(new float2(1f, 1f), -3f, Line(0f, 0f, 0f, 0f), fg), W,
                  "a zero-length line is its point; a negative crown reads 0");
        }

        // T184: the tree filler's hole of a lift chord covers the rope line and the carrier envelope. The filler's 3 m hole margin adds the
        // rest of the trunk test's corridor.
        private static void Tc7FillerHole()
        {
            const string W = "trees/TC-7";
            LiftTypeDef tram = Type("tram");
            float half = LiftTreeCorridor.EnvelopeHalfM(tram);
            float3[] ring = LiftTreeCorridor.HoleRing(new float2(0f, 0f), new float2(700f, 700f), half);
            Check(ring != null && ring.Length == 4, W, "a span gives a 4-point ring");
            if (ring == null)
                return;
            float2 mid = new float2(350f, 350f);
            float2 side = math.normalize(new float2(1f, -1f));
            Check(Inside(ring, mid), W, "the rope line is inside the hole");
            Check(Inside(ring, mid + side * (half - 0.1f)), W, "the envelope edge is inside the hole");
            Check(!Inside(ring, mid + side * (half + 0.1f)), W, "just past the envelope is outside (the hole margin covers the rest)");
            Check(Inside(ring, new float2(-half * 0.5f, -half * 0.5f)), W, "past the bottom end within the half width: inside");
            float3[] dot = LiftTreeCorridor.HoleRing(new float2(5f, 5f), new float2(5f, 5f), 2f);
            Check(dot != null && Inside(dot, new float2(6f, 6f)) && !Inside(dot, new float2(8f, 5f)), W, "a zero-length chord gives its square");
            Check(LiftTreeCorridor.HoleRing(new float2(float.NaN, 0f), new float2(1f, 1f), 2f) == null, W, "a NaN end gives no hole");
            Check(LiftTreeCorridor.HoleRing(new float2(0f, 0f), new float2(1f, 1f), 0f) == null, W, "a zero half width gives no hole");
        }

        // a station end's footprint fells the trees through its walls and roof, whatever their height.
        private static void Tc10Footprint()
        {
            const string W = "trees/TC-10";
            // a 20 x 30 m station (bounds x -10..10, z -12..18) at (100, 5, 200), turned 90 deg: its local z points to world +x
            quaternion rot = quaternion.RotateY(math.radians(90f));
            LiftTreeCorridor.Footprint f = LiftTreeCorridor.FootprintOf(new float3(100f, 5f, 200f), rot, new float3(-10f, 0f, -12f), new float3(10f, 9f, 18f));
            CheckNear(Check, 1.0, math.dot(f.Fwd, new float2(1f, 0f)), 1e-5, W, "turned 90 deg: forward is +x");
            CheckNear(Check, 0.0, LiftTreeCorridor.FootprintDistanceM(new float2(100f, 200f), f), 1e-5, W, "the center is inside");
            CheckNear(Check, 0.0, LiftTreeCorridor.FootprintDistanceM(new float2(117.9f, 200f), f), 1e-4, W, "17.9 m forward (bounds 18) is inside");
            CheckNear(Check, 2.0, LiftTreeCorridor.FootprintDistanceM(new float2(120f, 200f), f), 1e-4, W, "2 m past the front wall");
            CheckNear(Check, 3.0, LiftTreeCorridor.FootprintDistanceM(new float2(85f, 200f), f), 1e-4, W, "3 m past the back wall (z -12)");
            CheckNear(Check, 5.0, LiftTreeCorridor.FootprintDistanceM(new float2(121f, 186f), f), 1e-4, W, "a corner: 3 and 4 m out = 5 m");
            // the rule: trunk inside or within 1.5 m falls; a crown over the roof by more than 0.5 m falls; a crown just short stands
            Check(LiftTreeCorridor.FellsInFootprint(0f, 0f) && LiftTreeCorridor.FellsInFootprint(1.5f, 0f), W, "a trunk inside or at the wall falls");
            Check(!LiftTreeCorridor.FellsInFootprint(1.6f, 1f), W, "a trunk 1.6 m out with a 1 m crown stands (it reaches 0.6 m from the wall)");
            Check(LiftTreeCorridor.FellsInFootprint(4f, 4.6f) && !LiftTreeCorridor.FellsInFootprint(4f, 4.4f), W,
                  "a 4 m crown 4 m out: over the roof by 0.6 m falls, by 0.4 m stands");
            Check(LiftTreeCorridor.FellsInFootprint(7.4f, 20f) && !LiftTreeCorridor.FellsInFootprint(8.6f, 20f), W, "the crown is capped at MaxCrownM (8 m)");
            Check(!LiftTreeCorridor.FellsInFootprint(float.NaN, 0f) && !LiftTreeCorridor.FellsInFootprint(float.PositiveInfinity, 0f) &&
                  !LiftTreeCorridor.FellsInFootprint(-1f, 0f), W, "a bad distance fells nothing");
            // the filler hole and the search box
            float3[] ring = LiftTreeCorridor.FootprintRing(f, 0f);
            Check(ring != null && ring.Length == 4 && Inside(ring, new float2(117f, 209f)) && !Inside(ring, new float2(119f, 200f)) &&
                  !Inside(ring, new float2(100f, 211f)), W, "the ring is the turned footprint");
            float3[] grown = LiftTreeCorridor.FootprintRing(f, 1f);
            Check(grown != null && Inside(grown, new float2(118.9f, 200f)) && !Inside(grown, new float2(119.1f, 200f)), W, "a grown ring");
            LiftTreeCorridor.FootprintBox(f, 8f, out float2 bmin, out float2 bmax);
            CheckNear(Check, 80.0, bmin.x, 1e-3, W, "search box min x (back wall 88 - 8)");
            CheckNear(Check, 126.0, bmax.x, 1e-3, W, "search box max x (front wall 118 + 8)");
            Check(LiftTreeCorridor.FootprintRing(new LiftTreeCorridor.Footprint { Center = new float2(float.NaN, 0f) }, 0f) == null, W, "a NaN footprint gives no hole");
        }

        private static bool Inside(float3[] ring, float2 p)
        {
            bool inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                float2 a = ring[i].xz, b = ring[j].xz;
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        private static void Tc8Height()
        {
            LiftTypeDef fg = Type(SkiCatalog.Lifts[0].Id);
            // A 200 m span, rope 100 m up at both ends: mid-span sag allowance 0.04 x 200 = 8 m, rope 92 m there.
            var line = new List<LiftTreeCorridor.Segment>
            {
                new LiftTreeCorridor.Segment(new float3(0f, 100f, 0f), new float3(0f, 100f, 200f)),
            };
            CheckNear(Check, 92.0, LiftTreeCorridor.RopeYAt(new float2(0f, 100f), line), 1e-3, "trees/TC-8", "mid-span rope height with sag");
            CheckNear(Check, 100.0, LiftTreeCorridor.RopeYAt(new float2(0f, 0f), line), 1e-3, "trees/TC-8", "rope height at a tower");
            float floor = 92f - fg.HangM;
            Check(!LiftTreeCorridor.Fells(new float2(0f, 100f), 3f, floor - LiftTreeCorridor.HeightClearM - 0.1f, line, fg), "trees/TC-8",
                  "a tree top under the carrier floor less the clearance stands");
            Check(LiftTreeCorridor.Fells(new float2(0f, 100f), 3f, floor - LiftTreeCorridor.HeightClearM + 0.1f, line, fg), "trees/TC-8",
                  "a tree top inside the clearance falls");
            Check(LiftTreeCorridor.Fells(new float2(0f, 100f), 3f, float.NaN, line, fg), "trees/TC-8", "an unknown tree height falls (plan rule)");
            Check(!LiftTreeCorridor.Fells(new float2(50f, 100f), 3f, 0f, line, fg), "trees/TC-8", "a tree outside the corridor stays");
            var flat = Line(0f, 0f, 0f, 200f);
            Check(LiftTreeCorridor.Fells(new float2(0f, 100f), 3f, -1000f, flat, fg), "trees/TC-8", "a segment without heights keeps the plan rule");
            Check(!LiftTreeCorridor.ClearsUnder(10f, float.NaN, fg.HangM), "trees/TC-8", "NaN rope never clears");
        }

        private static void Tc9CrownFromSizes()
        {
            const string W = "trees/TC-9";
            CheckNear(Check, 6.0, LiftTreeCorridor.CrownFromSizes(new float3(12f, 20f, 10f), new float3(11f, 22f, 11f)), 1e-5, W, "crown = half the widest xz");
            CheckNear(Check, 7.0, LiftTreeCorridor.CrownFromSizes(new float3(12f, 20f, 10f), new float3(11f, 22f, 14f)), 1e-5, W, "the elderly tree may be wider");
            CheckNear(Check, 22.0, LiftTreeCorridor.TopFromSizes(new float3(12f, 20f, 10f), new float3(11f, 22f, 11f)), 1e-5, W, "top = the taller grown state");
            CheckNear(Check, 0.0, LiftTreeCorridor.CrownFromSizes(new float3(float.NaN, 1f, -3f), new float3(-1f, 1f, float.PositiveInfinity)), 1e-5, W, "bad sizes read 0");
            LiftTypeDef fg = Type("fixedGrip");
            var line = Line(0f, 0f, 0f, 400f);
            float crown = LiftTreeCorridor.CrownFromSizes(new float3(12f, 20f, 12f), new float3(12f, 20f, 12f));
            Check(LiftTreeCorridor.Fells(new float2(8.5f, 200f), crown, line, fg), W, "a 12 m wide conifer 8.5 m out reaches over the chairs: falls");
            Check(!LiftTreeCorridor.Fells(new float2(8.5f, 200f), crown / 4f, line, fg), W, "a quarter-size crown read leaves it standing");
            Check(LiftTreeCorridor.CrownClearM >= 0.63f + 0.5f - 1e-4f, W, "CrownClearM covers the gondola swing (0.63 m) + 0.5 m");
        }
    }
}
