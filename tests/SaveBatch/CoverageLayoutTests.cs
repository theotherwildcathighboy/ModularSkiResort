// SL-CR (1.1, T4): the bowl coverage rows. See the Program.cs header.
//   SL-CR1 the row is the plan's v1 (CoverageRow 69 bytes per element, m_Key:i32 m_C0..m_C7:i64), it appends after the trail rows, right after
//          T3's TrailSnow (rows 19, 20: the wave-2 merge order), and no dated release holds it (an older build skips it as unknown).
//   SL-CR2 an element with every word set (negative key, high bits) survives save + reload byte for byte; Of / ToMaskRow are inverse.
//   SL-CR3 the plan's merge-pass case: a 20 ha bowl with a tree island (an erased disc: one hole), at negative world coordinates, written as
//          a save would write the trail (SkiTrail with the cell size in m_StepCm, its fall line points, its coverage rows): read back in
//          any row order it is the same mask (checksum, area, pieces, holes, outline), and the bowl's save growth is <= 1 MB. The largest
//          bowl the rules allow (CoverageRules.MaxAreaM2) stays under 1 MB too.

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace SaveBatch
{
    public static class CoverageLayoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static bool C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private const int OneMb = 1024 * 1024;

        public static void Run(Func<bool, string, string, bool> check, string root)
        {
            s_Check = check;
            Row(root);
            Element();
            TwentyHectares();
            Largest();
        }

        private static void Row(string root)
        {
            SaveLayouts.Layout row = SaveLayouts.All.FirstOrDefault(r => r.TypeName == "SkiCoverageRow");
            if (!C(row != null, "SL-CR1", "SkiCoverageRow row missing from SaveLayouts.All"))
                return;
            C(row.Short == "CoverageRow" && row.Kind == SaveLayouts.KindBuffer && row.Versions.Length == 1 && row.Current.Bytes == 69 &&
              row.Current.Appended == "m_Key:i32 m_C0:i64 m_C1:i64 m_C2:i64 m_C3:i64 m_C4:i64 m_C5:i64 m_C6:i64 m_C7:i64",
              "SL-CR1", "CoverageRow is one IBufferElementData layout of 69 bytes with the plan's row 20 fields in order");
            int c = Array.IndexOf(SaveLayouts.All, row), p = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailPoint");
            C(p >= 0 && c > p, "SL-CR1", "CoverageRow appends after the trail rows");
            int ts = Array.FindIndex(SaveLayouts.All, r => r.TypeName == "SkiTrailSnow");
            C(ts > p && c == ts + 1, "SL-CR1", "CoverageRow is row 20, right after TrailSnow (19): the wave-2 order");
            string path = System.IO.Path.Combine(root, "release", "CHANGELOG.md");
            if (System.IO.File.Exists(path))
            {
                string dated = null;
                foreach (string l in System.IO.File.ReadAllLines(path))
                {
                    if (l.StartsWith("## "))
                        dated = l.Contains("unreleased") || l.StartsWith("## 1.1.0 ") ? null : l; // 1.1.0 is the release that adds the row
                    else if (dated != null && l.Contains("Layout versions:"))
                        C(!l.Contains("CoverageRow"), "SL-CR1", "a dated release before 1.1.0 already names the coverage row: " + dated);
                }
            }
            C(LayoutTests.Dated(root, "1.1.0") || !LayoutTests.Shipped.Any(s => s.StartsWith("SkiCoverageRow")), "SL-CR1", "the coverage row is in LayoutTests.Shipped before 1.1.0 is dated in the changelog");
        }

        private static void Element()
        {
            var src = new SkiCoverageRow
            {
                m_Key = CoverageMask.Key(-1234, -77),
                m_C0 = unchecked((long)0xFFEEDDCCBBAA9988UL),
                m_C1 = 0x0102030405060708L,
                m_C2 = -1L,
                m_C3 = long.MinValue,
                m_C4 = long.MaxValue,
                m_C5 = 0x00FF00FF00FF00FFL,
                m_C6 = 1L,
                m_C7 = unchecked((long)0x8000000000000001UL),
                m_Version = SkiCoverageRow.CurrentVersion,
            };
            var w = new ByteWriter();
            src.Serialize(w);
            C(w.Bytes.Count == 69, "SL-CR2", "SkiCoverageRow wrote " + w.Bytes.Count + " bytes, want 69");
            var back = new SkiCoverageRow();
            back.Deserialize(new ByteReader(w.Bytes));
            C(Same(back, src) && back.m_Version == 1, "SL-CR2", "a SkiCoverageRow field did not come back after save + reload");
            C(CoverageMask.RowOf(back.m_Key) == -1234 && CoverageMask.ChunkOf(back.m_Key) == -77, "SL-CR2", "the key's row / chunk did not decode");
            C(Same(SkiCoverageRow.Of(back.ToMaskRow()), src), "SL-CR2", "Of(ToMaskRow()) is not the identity");
        }

        private static void TwentyHectares()
        {
            // 20 ha: a feathered disc covering 20.2 ha (r about 290 m), a 30 m tree island erased inside it, at negative world coordinates
            float2 center = new float2(-3100f, -5200f);
            var mask = new CoverageMask(CoverageRules.DefaultStepCm);
            CoverageRules.Disc(mask, center, CoverageRules.RadiusForAreaM2(202000f), false);
            CoverageRules.Disc(mask, center + new float2(60f, 40f), 30f, true);
            MaskFacts f = CoverageRules.Facts(mask);
            C(f.Pieces == 1 && f.Holes == 1 && f.AreaM2 > 195000f && f.AreaM2 < 205000f && CoverageRules.Refusal(f) == null, "SL-CR3",
              $"the 20 ha fixture: {f.AreaM2:F0} m2, {f.Pieces} piece(s), {f.Holes} hole(s), refusal {CoverageRules.Refusal(f)}");
            Func<float2, float> height = p => 1800f - 0.35f * (p.y - center.y) - 0.1f * (p.x - center.x);
            BowlLines lines = CoverageRules.FallLines(CoverageRules.Grid(mask), height);
            if (!C(lines != null && lines.Main != null, "SL-CR3", "the 20 ha bowl has no main fall line"))
                return;
            TrailShape spine = lines.Main;
            MaskRow[] rows = CoverageRules.ToRows(mask);
            SkiTrail trail = SkiTrail.New(TrailRules.TrailBowl, 0, mask.StepCm, TrailRules.Fee(TrailRules.TrailBowl, 0, f.AreaM2), 3000);

            // "save": the trail's component block, its point buffer and its coverage buffer
            var tw = new ByteWriter();
            trail.Serialize(tw);
            var pw = new ByteWriter();
            for (int k = 0; k < spine.Count; k++)
                SkiTrailPoint.New(TrailRules.ToCm(spine.Pos[k].x), TrailRules.ToCm(spine.Pos[k].y), TrailRules.ToCm(spine.Width[k]), spine.Flags[k]).Serialize(pw);
            var cw = new ByteWriter();
            foreach (MaskRow r in rows)
                SkiCoverageRow.Of(r).Serialize(cw);
            int growth = tw.Bytes.Count + pw.Bytes.Count + cw.Bytes.Count;
            C(cw.Bytes.Count == 69 * rows.Length, "SL-CR3", "the coverage block is " + cw.Bytes.Count + " bytes, want 69 x " + rows.Length);
            C(growth <= OneMb, "SL-CR3", "the 20 ha bowl grows the save by " + growth + " bytes, over 1 MB");

            // "load": every element back, in the saved order and reversed (a reader must not depend on the order)
            var t = new SkiTrail();
            t.Deserialize(new ByteReader(tw.Bytes));
            var cr = new ByteReader(cw.Bytes);
            var loaded = new List<MaskRow>();
            for (int i = 0; i < rows.Length; i++)
            {
                var e = new SkiCoverageRow();
                e.Deserialize(cr);
                loaded.Add(e.ToMaskRow());
            }
            C(cr.Pos == cw.Bytes.Count, "SL-CR3", "rows read " + cr.Pos + " of " + cw.Bytes.Count + " bytes");
            CoverageMask back = CoverageRules.FromRows(loaded, t.m_StepCm, out int dups);
            loaded.Reverse();
            CoverageMask backReversed = CoverageRules.FromRows(loaded, t.m_StepCm, out _);
            MaskFacts bf = CoverageRules.Facts(back);
            ulong sum = CoverageRules.Checksum(mask);
            C(dups == 0 && t.m_Kind == TrailRules.TrailBowl && t.m_StepCm == CoverageRules.DefaultStepCm, "SL-CR3", "the reloaded trail lost its kind or cell size");
            C(CoverageRules.Checksum(back) == sum && CoverageRules.Checksum(backReversed) == sum, "SL-CR3", "the reloaded mask differs (checksum)");
            C(Math.Abs(bf.AreaM2 - f.AreaM2) < 0.5f && bf.Holes == 1 && bf.Pieces == 1 && bf.InsideCells == f.InsideCells, "SL-CR3",
              $"the reloaded bowl: {bf.AreaM2:F0} m2, {bf.Holes} hole(s), {bf.Pieces} piece(s)");
            List<float2[]> o0 = CoverageRules.Outline(CoverageRules.Grid(mask)), o1 = CoverageRules.Outline(CoverageRules.Grid(back));
            C(o0.Count == 2 && o1.Count == 2 && o0[0].Length == o1[0].Length && o0[1].Length == o1[1].Length, "SL-CR3",
              "the reloaded outline differs (" + o1.Count + " loop(s))");
            Program.Info($"SL-CR 20 ha bowl with a tree island: {f.AreaM2 / 10000f:F2} ha, {rows.Length} rows, save growth {growth} bytes " +
                         $"(trail {tw.Bytes.Count} + {spine.Count} points {pw.Bytes.Count} + rows {cw.Bytes.Count}); {lines.Lines.Count} fall line(s), " +
                         $"main {TrailRules.LengthM(spine):F0} m; outline {o0[0].Length} + {o0[1].Length} points");
        }

        private static void Largest()
        {
            // the largest bowl the rules take: a disc just under MaxAreaM2 (4 km2) costs about 69 x (rows x chunks) bytes
            var mask = new CoverageMask(CoverageRules.DefaultStepCm);
            CoverageRules.Disc(mask, new float2(1000f, 2000f), CoverageRules.RadiusForAreaM2(CoverageRules.MaxAreaM2 * 0.98f), false);
            MaskFacts f = CoverageRules.Facts(mask);
            int bytes = CoverageRules.ToRows(mask).Length * 69;
            C(CoverageRules.Refusal(f) == null && bytes <= OneMb, "SL-CR3",
              $"the largest bowl ({f.AreaM2 / 1e6f:F2} km2, refusal {CoverageRules.Refusal(f)}) saves {bytes} bytes of rows, over 1 MB");
            Program.Info($"SL-CR largest bowl {f.AreaM2 / 1e6f:F2} km2: {bytes} bytes of rows");
        }

        private static bool Same(SkiCoverageRow a, SkiCoverageRow b) =>
            a.m_Key == b.m_Key && a.m_C0 == b.m_C0 && a.m_C1 == b.m_C1 && a.m_C2 == b.m_C2 && a.m_C3 == b.m_C3 && a.m_C4 == b.m_C4 &&
            a.m_C5 == b.m_C5 && a.m_C6 == b.m_C6 && a.m_C7 == b.m_C7;
    }
}
