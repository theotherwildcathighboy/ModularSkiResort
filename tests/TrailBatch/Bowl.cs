// T4 (PLAN-1.1, bowls): the pure mask rules, CoverageRules.cs. Cases TB-B1..TB-B12:
// - TB-B1 the row key (row and 64-cell chunk, signed 16 bit) and the cell to chunk mapping on both sides of 0
// - TB-B2 the brush: full inside, feathered edge, nothing outside; paint keeps the higher value, erase lowers; a repeat changes nothing
// - TB-B3 the area: a disc's coverage-weighted area against the feathered disc's integral
// - TB-B4 pieces (8-connected: a corner touch is one piece) and holes (an erased island inside; a bite at the edge is none)
// - TB-B5 the outline: outer loop counter-clockwise, hole loops clockwise, the area of the outer loop near the inside cells', simplified
// - TB-B6 the rows: sorted, no zero chunk, 69 bytes each; a round trip in any order is the same mask; a duplicate key is counted
// - TB-B7 the fall lines on a tilted plane with a tree island: from the top to the lowest point, never climbing, inside the mask and off
//         the island, 10 m points, widths in range, more entries for a bigger bowl
// - TB-B8 the refusals: too small, too large, in pieces; a flat bowl still has a line
// - TB-B9 money: a bowl pays the natural piste fee by its area; an edit pays the delta only
// - TB-B10 the snow share: coverage-weighted, unmeasured samples count nowhere, none measured = NaN
// - TB-B11 the drape mesh data and TB-B12 the snow sample points
// - TB-B13 / TB-B14 (wave-2 merge, after wave 1's TrailRules.UndoMoney, TB-25): a bowl create + undo and a cut-out + undo book money
//         through ChargedForCost / UndoMoney (each nets 0, a redo books the step alone); the cut-out pays 0 and keeps m_Paid, and its
//         undo restores the mask from the snapshot rows

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void BowlTests()
        {
            BowlKey();
            BowlBrush();
            BowlArea();
            BowlPieces();
            BowlOutline();
            BowlRows();
            BowlLinesTest();
            BowlRefusal();
            BowlMoney();
            BowlSnow();
            BowlDrapeAndSamples();
            BowlUndoMoney();
        }

        private static CoverageMask DiscMask(float2 c, float r) => DiscMask(c, r, CoverageRules.DefaultStepCm);

        private static CoverageMask DiscMask(float2 c, float r, int stepCm)
        {
            var m = new CoverageMask(stepCm);
            CoverageRules.Disc(m, c, r, false);
            return m;
        }

        private static void BowlKey()
        {
            int[] rows = { 0, 1, -1, 32767, -32768, 1234, -999 };
            int[] chunks = { 0, 1, -1, 32767, -32768, -77, 500 };
            bool ok = true;
            foreach (int r in rows)
                foreach (int c in chunks)
                {
                    int k = CoverageMask.Key(r, c);
                    ok &= CoverageMask.RowOf(k) == r && CoverageMask.ChunkOf(k) == c;
                }
            Check(ok, "TB-B1", "Key / RowOf / ChunkOf do not round trip over signed 16-bit rows and chunks");
            var m = new CoverageMask(CoverageRules.DefaultStepCm);
            m.Set(-1, -1, 200);
            m.Set(63, 0, 100);
            m.Set(64, 0, 50);
            Check(m.Get(-1, -1) == 200 && m.Get(63, 0) == 100 && m.Get(64, 0) == 50 && m.Get(0, 0) == 0 && m.ChunkCount == 3, "TB-B1",
                  "cells -1, 63 and 64 do not land in three chunks (" + m.ChunkCount + ")");
            Check(m.CellOf(-0.01f) == -1 && m.CellOf(0f) == 0 && m.CellOf(3.49f) == 0 && m.CellOf(3.5f) == 1, "TB-B1", "CellOf does not floor at 3.5 m cells");
            m.Set(64, 0, 0);
            m.Compact();
            Check(m.ChunkCount == 2, "TB-B1", "Compact kept an all-zero chunk");
        }

        private static void BowlBrush()
        {
            var m = new CoverageMask(CoverageRules.DefaultStepCm);
            float2 c = new float2(100f, 100f);
            int n = CoverageRules.Dab(m, c, 40f, false);   // r 20, inner 15
            Check(n > 0 && m.At(c) == 255 && m.At(c + new float2(14f, 0f)) == 255, "TB-B2", "the brush core is not full");
            byte edge = m.At(c + new float2(17.5f, 0f));
            Check(edge > 0 && edge < 255, "TB-B2", "the feathered edge is " + edge);
            Check(m.At(c + new float2(21f, 0f)) == 0 && m.At(c + new float2(0f, 25f)) == 0, "TB-B2", "the brush painted outside its radius");
            Check(CoverageRules.Dab(m, c, 40f, false) == 0, "TB-B2", "a repeated dab changed cells");
            CoverageRules.Dab(m, c + new float2(10f, 0f), 6f, false);
            Check(m.At(c) == 255, "TB-B2", "paint lowered a cell");
            CoverageRules.Dab(m, c, 10f, true);
            Check(m.At(c) == 0 && m.At(c + new float2(14f, 0f)) == 255, "TB-B2", "erase did not clear the core or reached too far");
            var big = new CoverageMask(CoverageRules.DefaultStepCm);
            CoverageRules.Dab(big, c, 5000f, false);
            Check(big.At(c + new float2(205f, 0f)) == 0, "TB-B2", "the brush size is not clamped to " + CoverageRules.MaxBrushM + " m");
            var line = new CoverageMask(CoverageRules.DefaultStepCm);
            CoverageRules.Stroke(line, new float2(0f, 0f), new float2(200f, 0f), 20f, false);
            Check(line.At(new float2(100f, 0f)) == 255 && line.At(new float2(100f, 12f)) == 0, "TB-B2", "a stroke is not a 20 m wide band");
        }

        private static void BowlArea()
        {
            float r = 100f, ri = r * (1f - CoverageRules.FeatherShare);
            double want = Math.PI * ri * ri + 2.0 * Math.PI / (r - ri) * (r * r * r / 6.0 - r * ri * ri / 2.0 + ri * ri * ri / 3.0);
            float a = CoverageRules.AreaM2(DiscMask(new float2(500f, -300f), r));
            Check(Math.Abs(a - want) / want < 0.02, "TB-B3", $"a 100 m disc covers {a:F0} m2, want {want:F0} (2 %)");
            Check(Math.Abs(CoverageRules.DiscAreaM2(r) - want) < 1.0 && Math.Abs(CoverageRules.RadiusForAreaM2((float)want) - r) < 0.01f, "TB-B3",
                  "DiscAreaM2 / RadiusForAreaM2 disagree with the feathered disc integral");
        }

        private static void BowlPieces()
        {
            CoverageMask two = DiscMask(new float2(0f, 0f), 60f);
            CoverageRules.Disc(two, new float2(400f, 0f), 60f, false);
            MaskFacts f2 = CoverageRules.Facts(two);
            Check(f2.Pieces == 2 && CoverageRules.Refusal(f2) == "REFUSE_BOWL_SPLIT", "TB-B4", "two discs: " + f2.Pieces + " piece(s), " + CoverageRules.Refusal(f2));
            var corner = new CoverageMask(CoverageRules.DefaultStepCm);
            corner.Set(0, 0, 255);
            corner.Set(1, 1, 255);
            Check(CoverageRules.Facts(corner).Pieces == 1, "TB-B4", "two cells touching at a corner are not one piece (8-connected)");
            CoverageMask island = DiscMask(new float2(0f, 0f), 150f);
            CoverageRules.Disc(island, new float2(30f, -20f), 25f, true);
            MaskFacts fi = CoverageRules.Facts(island);
            Check(fi.Pieces == 1 && fi.Holes == 1, "TB-B4", "a disc with an erased island: " + fi.Pieces + " piece(s), " + fi.Holes + " hole(s)");
            CoverageMask bite = DiscMask(new float2(0f, 0f), 150f);
            CoverageRules.Disc(bite, new float2(150f, 0f), 40f, true);
            Check(CoverageRules.Facts(bite).Holes == 0, "TB-B4", "a bite at the edge counts as a hole");
            CoverageMask twoIslands = DiscMask(new float2(0f, 0f), 150f);
            CoverageRules.Disc(twoIslands, new float2(-60f, 0f), 20f, true);
            CoverageRules.Disc(twoIslands, new float2(60f, 0f), 20f, true);
            Check(CoverageRules.Facts(twoIslands).Holes == 2, "TB-B4", "two islands are not two holes");
        }

        private static void BowlOutline()
        {
            CoverageMask m = DiscMask(new float2(-200f, 300f), 120f);
            CoverageRules.Disc(m, new float2(-200f, 300f), 30f, true);
            MaskGrid g = CoverageRules.Grid(m);
            List<float2[]> loops = CoverageRules.Outline(g);
            if (!Check2(loops.Count == 2, "TB-B5", "a disc with an island has " + loops.Count + " loop(s), want 2"))
                return;
            float outer = CoverageRules.SignedArea(loops[0]), hole = CoverageRules.SignedArea(loops[1]);
            int inside = 0;
            for (int k = 0; k < g.V.Length; k++)
                if (g.Piece[k] == g.Largest)
                    inside++;
            float cells = inside * g.CellM * g.CellM;
            Check(outer > 0f && hole < 0f, "TB-B5", $"the outer loop is not counter-clockwise or the hole not clockwise ({outer:F0} / {hole:F0})");
            Check(Math.Abs(outer + hole - cells) / cells < 0.03f, "TB-B5", $"outline area {outer + hole:F0} m2 vs inside cells {cells:F0} m2");
            int raw = (int)(2 * Math.PI * 120f / g.CellM * 2);
            Check(loops[0].Length < raw / 2 && loops[0].Length >= 16, "TB-B5", "the outer loop is not simplified (" + loops[0].Length + " points)");
            bool near = true;
            foreach (float2 p in loops[0])
                near &= Math.Abs(math.distance(p, new float2(-200f, 300f)) - 120f * (1f - CoverageRules.FeatherShare * 0.5f)) < 10f;
            Check(near, "TB-B5", "an outer outline point lies far from the disc's half-coverage circle");
        }

        private static void BowlRows()
        {
            CoverageMask m = DiscMask(new float2(-30f, -40f), 90f);
            MaskRow[] rows = CoverageRules.ToRows(m);
            bool sorted = true, nonzero = true;
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0)
                {
                    int ra = CoverageMask.RowOf(rows[i - 1].Key), rb = CoverageMask.RowOf(rows[i].Key);
                    sorted &= ra < rb || (ra == rb && CoverageMask.ChunkOf(rows[i - 1].Key) < CoverageMask.ChunkOf(rows[i].Key));
                }
                bool any = false;
                for (int j = 0; j < 8; j++)
                    any |= rows[i].Word(j) != 0;
                nonzero &= any;
            }
            Check(rows.Length > 0 && sorted && nonzero, "TB-B6", "rows unsorted or a zero chunk written");
            var shuffled = new List<MaskRow>(rows);
            var rng = new System.Random(7);
            for (int i = shuffled.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                MaskRow t = shuffled[i];
                shuffled[i] = shuffled[j];
                shuffled[j] = t;
            }
            CoverageMask back = CoverageRules.FromRows(shuffled, m.StepCm, out int dups);
            Check(dups == 0 && CoverageRules.Checksum(back) == CoverageRules.Checksum(m) && Math.Abs(CoverageRules.AreaM2(back) - CoverageRules.AreaM2(m)) < 0.01f,
                  "TB-B6", "a shuffled round trip is not the same mask");
            bool cells = true;
            for (int cz = -40; cz <= 20 && cells; cz++)
                for (int cx = -40; cx <= 20; cx++)
                    cells &= back.Get(cx, cz) == m.Get(cx, cz);
            Check(cells, "TB-B6", "a cell differs after the round trip");
            shuffled.Add(rows[0]);
            CoverageRules.FromRows(shuffled, m.StepCm, out int dup1);
            Check(dup1 == 1, "TB-B6", "a duplicate key counted " + dup1);
            Check(CoverageRules.SavedBytes(rows.Length) == 4 + 69 * rows.Length, "TB-B6", "SavedBytes is not 69 per row");
        }

        private static void BowlLinesTest()
        {
            float2 c = new float2(1000f, 1000f);
            CoverageMask m = DiscMask(c, 250f);
            CoverageRules.Disc(m, c + new float2(20f, 0f), 35f, true);   // a tree island on the way down
            Func<float2, float> h = p => 2000f - 0.4f * (p.y - c.y) - 0.05f * (p.x - c.x);   // down toward +z
            MaskGrid g = CoverageRules.Grid(m);
            BowlLines lines = CoverageRules.FallLines(g, h);
            if (!Check2(lines != null && lines.Main != null, "TB-B7", "no fall line on a tilted 20 ha disc"))
                return;
            TrailShape main = lines.Main;
            float top = h(main.Pos[0]), bottom = h(main.Pos[main.Count - 1]);
            Check(top >= lines.TopM - 5f && bottom <= lines.BottomM + 5f, "TB-B7",
                  $"the main line runs {top:F0} -> {bottom:F0} m, the bowl {lines.TopM:F0} -> {lines.BottomM:F0} m");
            Check(main.Pos[0].y < c.y - 180f && main.Pos[main.Count - 1].y > c.y + 180f, "TB-B7", "the main line does not run from the upper rim to the lower");
            bool down = true, inside = true, offIsland = true, widths = true, spacing = true;
            for (int i = 0; i < main.Count; i++)
            {
                if (i > 0)
                {
                    down &= h(main.Pos[i]) <= h(main.Pos[i - 1]) + 0.5f;
                    spacing &= math.distance(main.Pos[i - 1], main.Pos[i]) <= TrailRules.PointStepM * 1.05f;
                }
                inside &= m.At(main.Pos[i]) >= CoverageRules.InsideValue;
                offIsland &= math.distance(main.Pos[i], c + new float2(20f, 0f)) > 35f * (1f - CoverageRules.FeatherShare);
                widths &= main.Width[i] >= TrailRules.MinWidthM && main.Width[i] <= TrailRules.MaxWidthM;
            }
            Check(down, "TB-B7", "the main line climbs somewhere");
            Check(inside, "TB-B7", "a main line point lies outside the mask");
            Check(offIsland, "TB-B7", "the main line crosses the tree island");
            Check(widths && spacing, "TB-B7", "a width out of range or points further apart than the point step");
            Check(TrailRules.Refusal(main) == null && (main.Flags[0] & TrailRules.PointControl) != 0 &&
                  (main.Flags[main.Count - 1] & TrailRules.PointControl) != 0, "TB-B7", "the main line is not a valid trail shape with control ends");
            float area = CoverageRules.LargestAreaM2(g);
            int want = math.clamp((int)(area / CoverageRules.AreaPerEntryM2) + 1, 1, CoverageRules.MaxEntries);
            Check(lines.Lines.Count >= 2 && lines.Lines.Count <= want, "TB-B7", $"{lines.Lines.Count} line(s) for {area / 10000f:F1} ha, want 2..{want}");
            bool allOk = true;
            foreach (TrailShape s in lines.Lines)
                allOk &= TrailRules.Refusal(s) == null && math.distance(s.Pos[s.Count - 1], lines.Exit) < 1f;
            Check(allOk, "TB-B7", "an extra line is not a valid shape or does not end at the exit");
            CoverageMask small = DiscMask(c, 40f);
            BowlLines one = CoverageRules.FallLines(CoverageRules.Grid(small), h);
            Check(one != null && one.Lines.Count == 1, "TB-B7", "a small bowl has " + (one?.Lines.Count ?? 0) + " line(s), want 1");
            Program.BowlInfoLine($"TB-B7 20 ha disc with an island: {lines.Lines.Count} lines, main {main.Count} points {TrailRules.LengthM(main):F0} m");
        }

        private static void BowlRefusal()
        {
            MaskFacts tiny = CoverageRules.Facts(DiscMask(new float2(0f, 0f), 20f));
            Check(CoverageRules.Refusal(tiny) == "REFUSE_BOWL_SMALL", "TB-B8", "a 20 m disc is not refused as too small: " + CoverageRules.Refusal(tiny));
            MaskFacts empty = CoverageRules.Facts(new CoverageMask(CoverageRules.DefaultStepCm));
            Check(CoverageRules.Refusal(empty) == "REFUSE_BOWL_SMALL", "TB-B8", "an empty mask is not refused");
            var wide = new CoverageMask(1000);
            CoverageRules.Stroke(wide, new float2(0f, 0f), new float2(6500f, 0f), 40f, false);
            Check(CoverageRules.Refusal(CoverageRules.Facts(wide)) == "REFUSE_BOWL_LARGE", "TB-B8", "a 6.5 km long mask is not refused as too large");
            MaskFacts ok = CoverageRules.Facts(DiscMask(new float2(0f, 0f), 60f));
            Check(CoverageRules.Refusal(ok) == null, "TB-B8", "a 60 m disc is refused: " + CoverageRules.Refusal(ok));
            BowlLines flat = CoverageRules.FallLines(CoverageRules.Grid(DiscMask(new float2(0f, 0f), 60f)), p => 500f);
            Check(flat != null && flat.Main != null && TrailRules.Refusal(flat.Main) == null, "TB-B8", "a flat bowl has no line (it must still have one)");
            Check(CoverageRules.Grid(new CoverageMask(CoverageRules.DefaultStepCm)) == null && CoverageRules.FallLines(null, p => 0f) == null, "TB-B8",
                  "an empty mask has a grid or lines");
        }

        private static void BowlMoney()
        {
            float area = 120000f;
            int fee = TrailRules.Fee(TrailRules.TrailBowl, 0, area);
            Check(fee > 0 && fee == TrailRules.Fee(TrailRules.TrailNatural, 0, area), "TB-B9", "a bowl does not pay the natural piste fee (" + fee + ")");
            Check(TrailRules.Fee(TrailRules.TrailBowl, TrailRules.FlagSnowmaking | TrailRules.FlagLights, area) == fee, "TB-B9",
                  "feature bits change a bowl's fee (a bowl is natural)");
            int bigger = TrailRules.Fee(TrailRules.TrailBowl, 0, area * 1.5f);
            int charge = TrailRules.EditCharge(fee, bigger, out int paid);
            Check(charge == bigger - fee && paid == bigger, "TB-B9", "growing a bowl charges " + charge + ", want the delta " + (bigger - fee));
            Check(TrailRules.EditCharge(paid, fee, out int paid2) == 0 && paid2 == paid, "TB-B9", "shrinking a bowl refunds or lowers m_Paid");
            Check(TrailRules.Capacity(SlopeBand.Blue, TrailRules.TrailBowl, 0, area) == TrailRules.Capacity(SlopeBand.Blue, TrailRules.TrailNatural, 0, area),
                  "TB-B9", "a bowl's capacity is not the natural piste's");
        }

        private static void BowlSnow()
        {
            var s = new List<float3> { new float3(0f, 0f, 1f), new float3(14f, 0f, 1f), new float3(28f, 0f, 0.5f), new float3(42f, 0f, 1f) };
            float share = CoverageRules.SnowShare(s, new[] { 1.2f, 0.5f, 2f, float.NaN }, 0.91f, out float depth);
            Check(Near(share, 1.5f / 2.5f, 1e-4f) && Near(depth, (1.2f + 0.5f + 1f) / 2.5f, 1e-4f), "TB-B10",
                  $"share {share:F3} / depth {depth:F3}, want 0.600 / 1.080");
            float none = CoverageRules.SnowShare(s, new[] { float.NaN, float.NaN, float.NaN, float.NaN }, 0.91f, out float d2);
            Check(float.IsNaN(none) && float.IsNaN(d2), "TB-B10", "no measured sample is not NaN");
        }

        private static void BowlDrapeAndSamples()
        {
            CoverageMask m = DiscMask(new float2(0f, 0f), 80f);
            var v = new List<float2>();
            var a = new List<float>();
            var t = new List<int>();
            CoverageRules.Drape(m, 2, v, a, t);
            bool alpha = true, idx = true;
            foreach (float x in a)
                alpha &= x >= 0f && x <= 1f;
            foreach (int i in t)
                idx &= i >= 0 && i < v.Count;
            Check(v.Count > 0 && t.Count % 3 == 0 && t.Count > 0 && alpha && idx && v.Count == a.Count, "TB-B11", "the drape mesh data is malformed");
            List<float3> pts = CoverageRules.SamplePoints(m, 14f);
            float inside = CoverageRules.Facts(m).InsideCells * m.CellM * m.CellM;
            float perSample = inside / Math.Max(1, pts.Count);
            Check(pts.Count > 0 && perSample > 120f && perSample < 280f, "TB-B12", $"{pts.Count} snow samples over {inside:F0} m2 ({perSample:F0} m2 each, want about 196)");
            bool weights = true;
            foreach (float3 p in pts)
                weights &= p.z >= CoverageRules.InsideValue / 255f - 1e-4f && p.z <= 1f && m.At(p.xy) >= CoverageRules.InsideValue;
            Check(weights, "TB-B12", "a snow sample outside the bowl or with a weight out of range");
        }

        /// <summary>TB-B13 / TB-B14: the money of a bowl step and its undo (TrailSystem.Bowls: CreateBowl pushes ChargedForCost(fee), EditBowl
        /// ChargedForCost(EditCharge); Undo books TrailRules.UndoMoney(Charged) and restores the snapshot's coverage rows).</summary>
        private static void BowlUndoMoney()
        {
            CoverageMask m = DiscMask(new float2(-2400f, 1800f), 220f);
            float area = CoverageRules.AreaM2(m);
            int fee = TrailRules.Fee(TrailRules.TrailBowl, 0, area);
            int create = TrailRules.ChargedForCost(fee);
            Check(fee > 0 && TrailRules.StepMoney(create) == -fee, "TB-B13", $"a bowl create takes its fee {fee}");
            Check(TrailRules.StepMoney(create) + TrailRules.UndoMoney(create) == 0 && TrailRules.UndoMoney(create) == fee, "TB-B13",
                  "bowl create + undo nets 0 (the undo gives the fee back, never charges it again)");
            Check(TrailRules.StepMoney(create) + TrailRules.UndoMoney(create) + TrailRules.StepMoney(create) == -fee, "TB-B13",
                  "bowl create + undo + redo = the create alone");

            // grow first (the edit pays the delta), then cut a 40 m tree island out of the grown bowl
            CoverageMask grown = m.Clone();
            CoverageRules.Disc(grown, new float2(-2400f + 200f, 1800f), 120f, false);
            int grownFee = TrailRules.Fee(TrailRules.TrailBowl, 0, CoverageRules.AreaM2(grown));
            int grow = TrailRules.ChargedForCost(TrailRules.EditCharge(fee, grownFee, out int paidGrown));
            Check(grow > 0 && paidGrown == grownFee && TrailRules.StepMoney(grow) + TrailRules.UndoMoney(grow) == 0, "TB-B14",
                  $"bowl grow pays the delta {grow} and its undo gives it back");
            MaskRow[] before = CoverageRules.ToRows(grown);
            CoverageMask cut = grown.Clone();
            CoverageRules.Disc(cut, new float2(-2400f, 1800f), 40f, true);
            float cutArea = CoverageRules.AreaM2(cut);
            int cutFee = TrailRules.Fee(TrailRules.TrailBowl, 0, cutArea);
            int cutCharge = TrailRules.EditCharge(paidGrown, cutFee, out int paidCut);
            int cutStep = TrailRules.ChargedForCost(cutCharge);
            Check(cutArea < CoverageRules.AreaM2(grown) && cutFee < grownFee && cutCharge == 0 && paidCut == paidGrown, "TB-B14",
                  "a cut-out pays 0 and keeps m_Paid (edits never refund, T4 call 7)");
            Check(TrailRules.StepMoney(cutStep) == 0 && TrailRules.UndoMoney(cutStep) == 0, "TB-B14", "a cut-out and its undo book no money");
            CoverageMask restored = CoverageRules.FromRows(before, cut.StepCm, out int dups);
            Check(dups == 0 && CoverageRules.Checksum(restored) == CoverageRules.Checksum(grown) && CoverageRules.Checksum(cut) != CoverageRules.Checksum(grown),
                  "TB-B14", "the cut-out's undo does not restore the grown mask from its snapshot rows");
            // the field sequence: create, grow, cut, undo x3: the city ends where it started
            int city = TrailRules.StepMoney(create) + TrailRules.StepMoney(grow) + TrailRules.StepMoney(cutStep);
            city += TrailRules.UndoMoney(cutStep) + TrailRules.UndoMoney(grow) + TrailRules.UndoMoney(create);
            Check(city == 0, "TB-B14", $"create, grow, cut, undo x3: the city is back to its start ({city})");
        }

        private static bool Check2(bool ok, string where, string msg)
        {
            Check(ok, where, msg);
            return ok;
        }

        private static void BowlInfoLine(string line) => Console.WriteLine("INFO  " + line);
    }
}
