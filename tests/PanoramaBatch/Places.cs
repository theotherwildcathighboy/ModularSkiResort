// Places.cs - 1.1 T353c host side of the place pictograms: the gates PB-badge (badges off every name, line, station and roof; caps;
// leaders; a row on its building's side of every line), PT-23 (elevation labels off the painted roofs), PICTO (the glyph table), XR (the
// export reserve guard's rule) and the C# raster of the glyph sheet.
// The places are T353b's (docs research 1.1 T353B-PLACES-CONTRACT.md): the scene's extras.json places[] (world records) painted into
// PanoramaWork.OvPlaces, as the hub feeds the game's export (r11 batch 3 replaced T353c's stub).

using System;
using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using SkiResortMod.Systems;

namespace PanoramaBatch
{
    internal static class Places
    {
        private const int FT = 1 << Pictos.Tickets, FF = 1 << Pictos.Food, FS = 1 << Pictos.School, FA = 1 << Pictos.FirstAid;

        // ---- gates ------------------------------------------------------------------------------------------------------------------------

        private static bool BoxesOverlap(float2 c0, float2 h0, float2 c1, float2 h1, float ang1)
        {
            // an axis-aligned badge box against a (possibly turned) box: sample the turned box's area
            float a = math.radians(ang1);
            float2 u = new float2(math.cos(a), math.sin(a)), v = new float2(-u.y, u.x);
            for (int gx = -4; gx <= 4; gx++)
                for (int gy = -2; gy <= 2; gy++)
                {
                    float2 p = c1 + u * (h1.x * gx / 4f) + v * (h1.y * gy / 2f);
                    if (math.abs(p.x - c0.x) < h0.x && math.abs(p.y - c0.y) < h0.y)
                        return true;
                }
            return false;
        }

        /// <summary>PB-badge (T353-DESIGN 2.4) on a rendered picture: every placed badge row is off every other placed label (names, lifts,
        /// elevations, tags; names along a path by their glyph spots), every visible trail and lift line, every visible painted building box
        /// and every lift end's keep-clear disc; rows at most Pictos.RowMax glyphs; caps; a leader crosses at most one trail line. PT-23:
        /// no elevation label over a painted building box. No labels: no badge at all.</summary>
        public static void Gates(Scene scene, string tag, string name, Poster.Result r, bool labels, Action<bool, string, string> check, Action<string> info)
        {
            var W = r.Work;
            int rows = W.Out.Count > 9 ? W.Out.Get(7) : 0, dropped = W.Out.Count > 9 ? W.Out.Get(8) : 0, lots = W.Out.Count > 9 ? W.Out.Get(9) : 0;
            if (!labels)
            {
                check(rows + lots == 0, "PB-badge", $"{tag} {name}: No labels paints no badge ({rows + lots})");
                return;
            }
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            int KB = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindBadge, KS = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindSpot;
            int KTP = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindTrailPath, KR = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindRoad;
            HFloats p = r.Placements;
            float sx = r.W / (float)TrailMapRules.MapUnits, sy = r.PaintH / (float)TrailMapRules.MapUnits;
            var roofs = new List<float4>();
            var lotBoxes = new List<float4>();   // T356 fix round: the painted lots (LineBox index below 0), also in roofs
            var lifts = Poster.LiftSegments(r.Lines, r.W, r.PaintH);
            var trailAll = new List<float4>();
            var trailLine = new List<int>();   // the line (record start) of each trailAll segment: a leader crosses a line once
            for (int i = 0; i + 2 < r.Lines.Count; i += 3 + 3 * (int)r.Lines.Get(i + 2))
            {
                int kind = (int)r.Lines.Get(i), n = (int)r.Lines.Get(i + 2);
                if (kind == PanoramaPasses.LineBox && n >= 4 && ((int)r.Lines.Get(i + 5) & PanoramaPasses.FlagVisible) != 0)
                {
                    float ax = r.Lines.Get(i + 3) * sx, ay = r.Lines.Get(i + 4) * sy, bx = r.Lines.Get(i + 9) * sx, by = r.Lines.Get(i + 10) * sy;
                    roofs.Add(new float4(math.min(ax, bx), math.min(ay, by), math.max(ax, bx), math.max(ay, by)));
                    if ((int)r.Lines.Get(i + 1) < 0)
                        lotBoxes.Add(roofs[roofs.Count - 1]);
                }
                if (kind == PanoramaPasses.LineTrail)
                    for (int k = 0; k + 1 < n; k++)
                    {
                        int a = i + 3 + 3 * k, b = a + 3;
                        if (((int)r.Lines.Get(a + 2) & PanoramaPasses.FlagVisible) != 0 && ((int)r.Lines.Get(b + 2) & PanoramaPasses.FlagVisible) != 0)
                        {
                            trailAll.Add(new float4(r.Lines.Get(a) * sx, r.Lines.Get(a + 1) * sy, r.Lines.Get(b) * sx, r.Lines.Get(b + 1) * sy));
                            trailLine.Add(i);
                        }
                    }
            }
            List<float2> ends = Poster.LiftEnds(r.Lines, r.W, r.PaintH);
            PosterRules.Lettering lt = PosterRules.LetteringOf(r.PaintH);
            var why = new List<string>();
            int nb = 0, bad = 0, glyphs = 0;
            var shownIds = new SortedSet<int>();
            var at_ = new List<string>();   // each row's center and size (px), for the crops of a review
            for (int k = 0; k + S - 1 < p.Count; k += S)
            {
                if ((int)p.Get(k) != KB)
                    continue;
                nb++;
                float2 c = new float2(p.Get(k + 2), p.Get(k + 3)), h = new float2(p.Get(k + 4), p.Get(k + 5)) * 0.5f;
                int mask = (int)p.Get(k + 8), count = 0;
                for (int id = 0; id < Pictos.Count; id++)
                    if ((mask & (1 << id)) != 0) { count++; shownIds.Add(id); }
                glyphs += count;
                at_.Add($"#{(int)p.Get(k + 1)}@{c.x:F0},{c.y:F0}/{2f * h.x:F0}x{2f * h.y:F0}");
                string at = $"badge row #{(int)p.Get(k + 1)} at {c.x:F0},{c.y:F0}";
                if (count > Pictos.RowMax || count != (int)p.Get(k + 7)) { bad++; why.Add($"{at}: {count} glyphs (max {Pictos.RowMax})"); }
                if (c.x - h.x < 0f || c.x + h.x > r.W || c.y - h.y < 0f || c.y + h.y > r.PaintH) { bad++; why.Add($"{at}: past the painting's edge"); }
                for (int q = 0; q + S - 1 < p.Count; q += S)
                {
                    if (q == k)
                        continue;
                    int kq = (int)p.Get(q);
                    if (kq == KTP || kq == KR)
                    {
                        for (float t = 0f; t <= p.Get(q + 7); t += 4f)
                        {
                            float2 pt = r.Work.PathPoint(q, t, out _);
                            if (math.abs(pt.x - c.x) < h.x && math.abs(pt.y - c.y) < h.y) { bad++; why.Add($"{at}: over a name along its line"); break; }
                        }
                        continue;
                    }
                    if (BoxesOverlap(c, h, new float2(p.Get(q + 2), p.Get(q + 3)), new float2(p.Get(q + 4), p.Get(q + 5)) * 0.5f, p.Get(q + 6)))
                    { bad++; why.Add($"{at}: over a placed label (kind {kq})"); }
                }
                foreach (float4 sg in trailAll)
                    if (PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.SegmentInBox(sg.xy - c, sg.zw - c, h.x, h.y)) { bad++; why.Add($"{at}: on a trail line"); break; }
                foreach (float4 sg in lifts)
                    if (PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.SegmentInBox(sg.xy - c, sg.zw - c, h.x, h.y)) { bad++; why.Add($"{at}: on a lift line"); break; }
                // T356 fix round (M2): a P / P$ row may sit on its own lot (the painted lot under its anchor)
                int ri0 = (int)p.Get(k + 1);
                bool lotRow0 = (ri0 + 1) * Pictos.RowStride <= W.Rows.Count && (int)W.Rows.Get(ri0 * Pictos.RowStride + 5) == Pictos.KindParking;
                float2 a0 = lotRow0 ? new float2(W.Rows.Get(ri0 * Pictos.RowStride) * sx, W.Rows.Get(ri0 * Pictos.RowStride + 1) * sy) : default;
                foreach (float4 b in roofs)
                {
                    if (lotRow0 && lotBoxes.Contains(b) && a0.x >= b.x && a0.x <= b.z && a0.y >= b.y && a0.y <= b.w)
                        continue;
                    if (c.x + h.x > b.x && c.x - h.x < b.z && c.y + h.y > b.y && c.y - h.y < b.w) { bad++; why.Add($"{at}: on a painted roof or lot"); break; }
                }
                foreach (float2 e in ends)
                {
                    float2 near = math.clamp(e, c - h, c + h);
                    if (math.distance(near, e) < lt.NamePx * PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.StationShare - 0.5f) { bad++; why.Add($"{at}: on a station"); break; }
                }
                float ax = p.Get(k + 9), ay = p.Get(k + 10);
                if (ax >= 0f)
                {
                    float2 a = new float2(ax, ay), e = math.clamp(a, c - h, c + h);
                    var crossed = new HashSet<int>();
                    for (int t = 0; t < trailAll.Count; t++)
                        if (Cross(a, e, trailAll[t].xy, trailAll[t].zw)) crossed.Add(trailLine[t]);
                    int cross = crossed.Count;
                    if (cross > PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.LeaderMaxCross) { bad++; why.Add($"{at}: its leader from {a.x:F0},{a.y:F0} to {e.x:F0},{e.y:F0} crosses {cross} trail lines"); }
                }
            }
            info($"PB-badge {tag} {name}: {nb} badge rows placed ({rows} building rows, {lots} P badges, {glyphs} glyphs: {string.Join(" ", shownIds)}), {dropped} dropped; rows {string.Join(" ", at_)}");
            int seen = 0;
            for (int k = 0; k + Pictos.OvStride <= W.Places.Count; k += Pictos.OvStride)
                if (W.Places.Get(k + 5) > 0.5f)
                    seen++;
            check(seen == 0 || nb > 0, "PB-badge", $"{tag} {name}: the scene's visible places show at least one badge row ({nb} rows, {seen} visible places)");
            check(bad == 0, "PB-badge", $"{tag} {name}: every badge row is off the names, the lines, the stations, the roofs and the edge; at most {Pictos.RowMax} glyphs; leaders cross at most one line ({bad}{(bad > 0 ? ": " + string.Join("; ", why) : "")})");
            check(rows <= Pictos.PosterRows && lots <= Pictos.PosterLots && rows + lots == nb, "PB-badge", $"{tag} {name}: caps {Pictos.PosterRows} rows and {Pictos.PosterLots} P badges ({rows}, {lots})");

            LotGates(tag, name, r, lotBoxes, sx, sy, check, info);

            // PB-side (r11 batch 3, the Ash Flat base row of T353c that read across the Cat Track from its lodge): no visible trail or lift line
            // runs between a row and its place's visible body (the center of the painted building box the anchor sits on; a stop, a lot or a
            // place without a box: the anchor itself). A leader does not excuse it on the fixtures: the row belongs on its building's side.
            var across = new List<string>();
            for (int k = 0; k + S - 1 < p.Count; k += S)
            {
                if ((int)p.Get(k) != KB)
                    continue;
                int ri = (int)p.Get(k + 1);
                if ((ri + 1) * Pictos.RowStride > W.Rows.Count)
                    continue;
                float2 a = new float2(W.Rows.Get(ri * Pictos.RowStride) * sx, W.Rows.Get(ri * Pictos.RowStride + 1) * sy);
                float2 body = BodyOf(roofs.FindAll(b => !lotBoxes.Contains(b)), a, (int)W.Rows.Get(ri * Pictos.RowStride + 5) == Pictos.KindParking);
                float2 c = new float2(p.Get(k + 2), p.Get(k + 3)), h = new float2(p.Get(k + 4), p.Get(k + 5)) * 0.5f, e = math.clamp(body, c - h, c + h);
                int cross = 0;
                foreach (float4 sg in trailAll)
                    if (Cross(body, e, sg.xy, sg.zw)) cross++;
                foreach (float4 sg in lifts)
                    if (Cross(body, e, sg.xy, sg.zw)) cross++;
                if (cross > 0)
                    across.Add($"row #{ri} at {c.x:F0},{c.y:F0}: {cross} line(s) between it and its place at {body.x:F0},{body.y:F0}");
            }
            check(across.Count == 0, "PB-side", $"{tag} {name}: every badge row sits on its place's side of every trail and lift line ({across.Count}{(across.Count > 0 ? ": " + string.Join("; ", across) : "")})");

            // PT-23: the elevations keep off the painted roofs (T353c roof rule; their very last pass excepted, which the fixtures never reach)
            var onRoof = new List<string>();
            for (int k = 0; k + S - 1 < p.Count; k += S)
            {
                if ((int)p.Get(k) != KS)
                    continue;
                float2 c = new float2(p.Get(k + 2), p.Get(k + 3)), h = new float2(p.Get(k + 4), p.Get(k + 5)) * 0.5f;
                foreach (float4 b in roofs)
                    if (c.x + h.x > b.x && c.x - h.x < b.z && c.y + h.y > b.y && c.y - h.y < b.w) { onRoof.Add($"spot {(int)p.Get(k + 1) >> 4} at {c.x:F0},{c.y:F0}"); break; }
            }
            check(onRoof.Count == 0, "PT-23", $"{tag} {name}: no elevation label over a painted building ({roofs.Count} visible building boxes; {onRoof.Count}{(onRoof.Count > 0 ? ": " + string.Join(", ", onRoof) : "")})");
        }

        /// <summary>T356 fix round (critique H3, M2), on a rendered picture: PB-lotbadge: no badge row but a lot's own P / P$ row overlaps a painted
        /// lot; PB-lotP: a P / P$ row whose anchor lies on a painted lot sits on that lot (its center inside the lot box) with no leader.</summary>
        private static void LotGates(string tag, string name, Poster.Result r, List<float4> lotBoxes, float sx, float sy, Action<bool, string, string> check, Action<string> info)
        {
            var W = r.Work;
            HFloats p = r.Placements;
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            int KB = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindBadge;
            var off = new List<string>();
            var onLot = new List<string>();
            int pOnLot = 0, pWithLot = 0;
            for (int k = 0; k + S - 1 < p.Count; k += S)
            {
                if ((int)p.Get(k) != KB)
                    continue;
                int ri = (int)p.Get(k + 1);
                if ((ri + 1) * Pictos.RowStride > W.Rows.Count)
                    continue;
                bool lotRow = (int)W.Rows.Get(ri * Pictos.RowStride + 5) == Pictos.KindParking;
                float2 a = new float2(W.Rows.Get(ri * Pictos.RowStride) * sx, W.Rows.Get(ri * Pictos.RowStride + 1) * sy);
                float2 c = new float2(p.Get(k + 2), p.Get(k + 3)), h = new float2(p.Get(k + 4), p.Get(k + 5)) * 0.5f;
                foreach (float4 b in lotBoxes)
                {
                    bool own = lotRow && a.x >= b.x && a.x <= b.z && a.y >= b.y && a.y <= b.w;
                    if (own)
                    {
                        pWithLot++;
                        bool inside = c.x >= b.x && c.x <= b.z && c.y >= b.y && c.y <= b.w && p.Get(k + 9) < 0f;
                        if (inside)
                            pOnLot++;
                        else
                            onLot.Add($"P row #{ri} at {c.x:F0},{c.y:F0} off its lot {b.x:F0},{b.y:F0} - {b.z:F0},{b.w:F0}{(p.Get(k + 9) >= 0f ? " (leader)" : "")}");
                        continue;
                    }
                    if (c.x + h.x > b.x && c.x - h.x < b.z && c.y + h.y > b.y && c.y - h.y < b.w)
                        off.Add($"row #{ri} at {c.x:F0},{c.y:F0} on the lot {b.x:F0},{b.y:F0} - {b.z:F0},{b.w:F0}");
                }
            }
            info($"PB-lotP {tag} {name}: {lotBoxes.Count} painted lot(s), {pWithLot} P row(s) anchored on one, {pOnLot} on their lot");
            check(off.Count == 0, "PB-lotbadge", $"{tag} {name}: no badge row but a lot's own P covers a painted lot ({off.Count}{(off.Count > 0 ? ": " + string.Join("; ", off) : "")})");
            check(onLot.Count == 0, "PB-lotP", $"{tag} {name}: each P / P$ row of a painted lot sits on its lot, no leader ({onLot.Count}{(onLot.Count > 0 ? ": " + string.Join("; ", onLot) : "")})");
        }

        /// <summary>PB-side: a place's visible body. The painted building box (px) under the anchor: the anchor within its x span and between its top
        /// (less a few px) and its bottom; the nearest in x wins. A lot, or an anchor on no box: the anchor.</summary>
        private static float2 BodyOf(List<float4> boxes, float2 a, bool lot)
        {
            float2 body = a;
            float best = float.MaxValue;
            if (lot)
                return body;
            foreach (float4 b in boxes)
                if (a.x >= b.x - 2f && a.x <= b.z + 2f && a.y >= b.y - 4f && a.y <= b.w + 2f && math.abs((b.x + b.z) * 0.5f - a.x) < best)
                {
                    best = math.abs((b.x + b.z) * 0.5f - a.x);
                    body = new float2((b.x + b.z) * 0.5f, (b.y + b.w) * 0.5f);
                }
            return body;
        }

        private static bool Cross(float2 a, float2 b, float2 c, float2 d)
        {
            float2 r = b - a, q = d - c;
            float den = r.x * q.y - r.y * q.x;
            if (math.abs(den) < 1e-6f)
                return false;
            float2 e = c - a;
            float t = (e.x * q.y - e.y * q.x) / den, u = (e.x * r.y - e.y * r.x) / den;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }

        /// <summary>PICTO: the glyph table walks (every glyph ends, ops known, coordinates in the unit square, Count glyphs); the badge colors (first
        /// aid green, never red); the raster adds overlapping parts (the first aid cross covers its area: the arms' overlap does not cancel);
        /// MergeRows (the contract's rules on a small set). XR: the export reserve guard's rule.</summary>
        public static void RuleTests(Action<bool, string, string> check, Action<string> info)
        {
            var t = HFloats.New();
            Pictos.Table(ref t);
            bool walks = (int)t.Get(0) == Pictos.Count, inUnit = true;
            int ops = 0;
            for (int g = 0; g < Pictos.Count && walks; g++)
            {
                int p = (int)t.Get(1 + g);
                while (p < t.Count && (int)t.Get(p) != Pictos.OpEnd)
                {
                    int op = (int)t.Get(p), b = op > Pictos.OpCut ? op - Pictos.OpCut : op, n, first;
                    if (b == Pictos.OpPoly) { n = (int)t.Get(p + 1); first = p + 2; }
                    else if (b == Pictos.OpDisc) { n = 1; first = p + 1; }
                    else if (b == Pictos.OpStroke || b == Pictos.OpRound) { n = (int)t.Get(p + 2); first = p + 3; }
                    else { walks = false; break; }
                    for (int j = 0; j < 2 * n; j++)
                        inUnit &= t.Get(first + j) >= 0f && t.Get(first + j) <= 1f;
                    p = first + 2 * n + (b == Pictos.OpDisc ? 1 : 0);
                    ops++;
                }
                walks &= p < t.Count;
            }
            check(walks && inUnit, "PICTO", $"the glyph table: {Pictos.Count} glyphs, {ops} shapes, every glyph ends, every point in the unit square");
            float3 aid = Pictos.BgColor(Pictos.BgOf(Pictos.FirstAid));
            check(aid.y > aid.x * 2f && aid.x < 60f && Pictos.BgOf(Pictos.Medical) == Pictos.BgBlue, "PICTO", $"first aid is white on green ({aid.x}, {aid.y}, {aid.z}), never a red cross; medical is an H on blue");
            // the cross's area: two arms 0.26 x 0.76 overlapping in 0.26 x 0.26 = 0.3276 of the glyph square
            var segs = HFloats.New();
            var cov = HFloats.New();
            const int side = 200;
            Pictos.GlyphSegs(ref t, ref segs, Pictos.FirstAid, 0f, 0f, side, false);
            PosterText.Fill(ref segs, ref cov, side, side);
            double sum = 0;
            for (int i = 0; i < cov.Count; i++)
                sum += cov.Get(i);
            double share = sum / (side * side);
            check(math.abs(share - 0.3276) < 0.01, "PICTO", $"overlapping parts add (canonical orientation): the first aid cross covers {share:F4} of its square (0.3276 expected)");
            // a poly drawn clockwise and one counterclockwise cover the same (the helper turns them)
            var a1 = HFloats.New(); a1.Add(1); a1.Add(Pictos.OpPoly); a1.Add(4); a1.Add(0.1f); a1.Add(0.1f); a1.Add(0.9f); a1.Add(0.1f); a1.Add(0.9f); a1.Add(0.9f); a1.Add(0.1f); a1.Add(0.9f);
            a1.Add(Pictos.OpPoly); a1.Add(4); a1.Add(0.3f); a1.Add(0.3f); a1.Add(0.3f); a1.Add(0.7f); a1.Add(0.7f); a1.Add(0.7f); a1.Add(0.7f); a1.Add(0.3f); a1.Add(0);
            a1.Set(0, 1);
            var tab = HFloats.New(); tab.Add(1); tab.Add(2);
            for (int i = 1; i < a1.Count; i++) tab.Add(a1.Get(i));
            segs.Clear();
            Pictos.GlyphSegs(ref tab, ref segs, 0, 0f, 0f, side, false);
            PosterText.Fill(ref segs, ref cov, side, side);
            sum = 0;
            for (int i = 0; i < cov.Count; i++)
                sum += cov.Get(i);
            check(math.abs(sum / (side * side) - 0.64) < 0.01, "PICTO", $"a clockwise and a counterclockwise polygon inside it fill as one ({sum / (side * side):F4} of 0.64)");

            // MergeRows: two lodges 30 px apart merge (union of facts, the higher anchor), a lot near them stays its own P row, a hidden record
            // makes no row, the base lodge ranks first, two lots merge with P$ only at half or more of the spaces paid
            var ov = HFloats.New();
            void Rec(int kind, float x, float y, int facts, float spaces, float vis, float dist)
            {
                ov.Add(kind); ov.Add(x); ov.Add(y); ov.Add(facts); ov.Add(spaces); ov.Add(vis); ov.Add(dist);
            }
            Rec(Pictos.KindResort, 500, 600, FF | FT, 0, 1, 40);
            Rec(Pictos.KindResort, 520, 590, FS, 0, 1, 80);
            Rec(Pictos.KindParking, 530, 600, Pictos.FactParking, 100, 1, 60);
            Rec(Pictos.KindParking, 540, 610, Pictos.FactParking | Pictos.FactPaid, 100, 1, 60);
            Rec(Pictos.KindResort, 100, 100, FF, 0, 1, 2000);
            Rec(Pictos.KindResort, 300, 300, FA, 0, 0, 500);
            var rows = HFloats.New();
            var scratch = HFloats.New();
            Pictos.MergeRows(ref ov, 1f, 1f, 50f, ref rows, ref scratch);
            int m = rows.Count / Pictos.RowStride;
            bool okRows = m == 3 && (int)rows.Get(2) == (FF | FT | FS) && rows.Get(1) == 590f && (int)rows.Get(7) == Pictos.RankBase
                && (int)rows.Get(Pictos.RowStride + 2) == (Pictos.FactParking | Pictos.FactPaid) && rows.Get(Pictos.RowStride + 3) == 200f
                && (int)rows.Get(2 * Pictos.RowStride + 7) == Pictos.RankFood;
            check(okRows, "PICTO", $"MergeRows: {m} rows (3 expected: base lodge + school merged, one P$ row of 200 spaces, a far lodge; the hidden patrol none)");

            // PT-key (r11 batch 3): the key's place glyphs flow into the left half past its rows (one list in two columns), so the band grows half a
            // row per extra glyph; up to the left half's rows they add none
            check(PosterRules.KeyRows(7, 0) == 7 && PosterRules.KeyRows(7, 7) == 7 && PosterRules.KeyRows(7, 8) == 8 && PosterRules.KeyRows(7, 9) == 8
                  && PosterRules.KeyRows(7, 11) == 9 && PosterRules.KeyRows(5, 11) == 8, "PT-key",
                "the key's rows: 7 left rows hold 0..7 glyphs in 7 rows, 9 glyphs in 8, all 11 in 9 (5 left rows and 11 glyphs: 8)");

            // XR (T353c, R12-SETTINGS-EXPORT-DIAG item 2): the reserve guard warns only on growth in two exports in a row; the first export
            // may grow it; slot 6's numbers (+16 first, +32 after a scheme change, 0, +16 after a season jump, 0) never warn
            int Run(double[] grew)
            {
                int streak = 0, warns = 0;
                for (int i = 0; i < grew.Length; i++)
                {
                    streak = PosterRules.ReserveStreak(i + 1, grew[i], streak, 8.0);
                    if (PosterRules.ReserveWarn(streak))
                        warns++;
                }
                return warns;
            }
            check(Run(new double[] { 16, 0, 0, 0, 0, 0, 0, 0, 32, 0, 16, 0 }) == 0, "XR", "slot 6's exports (first +16, after a scheme change +32, after a season jump +16): no warning");
            check(Run(new double[] { 16, 32 }) == 0, "XR", "one growth after a change (export 2: +32): no warning");
            check(Run(new double[] { 0, 32, 16 }) == 1, "XR", "growth on two exports in a row (+32, +16): one warning");
            check(Run(new double[] { 0, 9, 9, 9 }) == 2, "XR", "growth on three in a row: a warning on the second and the third");
            check(Run(new double[] { 0, 9, 0, 9, 0, 9 }) == 0, "XR", "growth on every other export: never two in a row, no warning");
            check(Run(new double[] { 0, 8, 8 }) == 0, "XR", "growth at the limit (8 MB) is no growth");
        }

        /// <summary>The C# raster of every glyph (PosterPaint's OpPicto: the poster's own drawing) at the given sides, on the poster's paper and
        /// on a dark strip, into a PNG for the critique sheet.</summary>
        public static string Sheet(string outPath, int[] sides)
        {
            int pad = 16, cell = 0;
            foreach (int s in sides)
                cell = Math.Max(cell, s + 2 * pad);
            int w = cell * Pictos.Count + pad * 2, h = (cell + 8) * sides.Length * 2 + pad;
            var canvas = HItems<uint>.New();
            canvas.Resize(w * h);
            uint paper = TrailMapRules.PackRgba(PosterRules.PanoPaper), dark = TrailMapRules.PackRgba(new float3(42, 47, 58));
            for (int i = 0; i < w * h; i++)
                canvas.Set(i, (i / w) < h / 2 ? paper : dark);
            var cmd = new List<float>();
            for (int bgRow = 0; bgRow < 2; bgRow++)
                for (int si = 0; si < sides.Length; si++)
                    for (int id = 0; id < Pictos.Count; id++)
                    {
                        int s = sides[si];
                        float x = pad + id * cell + (cell - s) * 0.5f, y = pad + (bgRow * sides.Length + si) * (cell + 8) + (cell - s) * 0.5f;
                        PosterRules.Picto(cmd, id, x, y, s);
                    }
            var cmdF = HFloats.New();
            foreach (float v in cmd)
                cmdF.Add(v);
            var glyphs = HFloats.New();
            Pictos.Table(ref glyphs);
            var pw = new PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>
            {
                Cmd = cmdF, Glyphs = glyphs, Segs = HFloats.New(), Cov = HFloats.New(), Hal = HFloats.New(), Canvas = canvas, W = w, H = h, PaintH = h,
            };
            pw.Commands();
            var raw = HItems<byte>.New();
            raw.Resize(h * PosterPng.RowBytes(w));
            for (int y = 0; y < h; y++)
                PosterPng.FilterRow(ref canvas, ref raw, w, y);
            byte[] chunk = new byte[2 << 20];
            var z = new MemoryStream();
            long zlen = PosterPng.Zlib(new PosterPng.ArraySource(raw.G.A, raw.Count), z, chunk);
            File.Delete(outPath);
            return PosterPng.Write(Path.GetDirectoryName(outPath), n => Path.GetFileName(outPath),
                st => PosterPng.Png(st, w, h, new PosterPng.ArraySource(z.GetBuffer(), zlen), chunk));
        }
    }
}
