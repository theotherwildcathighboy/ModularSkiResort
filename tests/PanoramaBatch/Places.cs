// Places.cs - 1.1 T353c host side of the place pictograms: a places STUB for the fixtures, the gates PB-badge (badges off every name,
// line, station and roof; caps; leaders), PT-23 (elevation labels off the painted roofs), PICTO (the glyph table), XR (the export reserve
// guard's rule) and the C# raster of the glyph sheet.
// The stub stands in for T353b's places (docs research 1.1 T353B-PLACES-CONTRACT.md: extras.json places[], PanoramaWork.OvPlaces): our
// buildings by their fixture names (a lodge sells food; the lodges by the base anchor sell tickets; the school, the patrol), the anchor the top
// of the building's painted box (LineBox); and SYNTHETIC records the fixtures do not hold (two lots by the base lodge, a bus stop, a motel's
// lodging by name, a restroom by the mid hut on Ash Flat). At the merge the overlay comes from T353b's OvPlaces instead.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using SkiResortMod.Systems;

namespace PanoramaBatch
{
    internal static class Places
    {
        private struct World
        {
            public int Kind, Facts, Building;
            public float Spaces, DistM;
            /// <summary>Map units from the building's box: dx from its center, dy from its bottom (a ground record); NaN = the box's top.</summary>
            public float Dx, Dy;
        }

        /// <summary>The panel badge side in map units (trailMapRules PICTO_PANEL_REM 16 over 0.52 rem per unit; T353b PanelPictoRem).</summary>
        private const float PanelSideU = 16f / 0.52f;

        private const int FT = 1 << Pictos.Tickets, FF = 1 << Pictos.Food, FS = 1 << Pictos.School, FA = 1 << Pictos.FirstAid, FR = 1 << Pictos.Restroom,
            FL = 1 << Pictos.Lodging, FB = 1 << Pictos.Bus;

        /// <summary>The stub's world records (see the file head).</summary>
        private static List<World> WorldOf(Scene s)
        {
            var lifts = HItems<PanoLift>.New();
            foreach (LiftIn l in s.Lifts)
                lifts.Add(new PanoLift { Base = l.Base });
            var bs = HItems<PanoBuilding>.New();
            foreach (BuildingIn b in s.Buildings)
                bs.Add(new PanoBuilding { X = b.X, Z = b.Z, W = b.W, D = b.D, H = b.H, AngleDeg = b.AngleDeg, Lodge = b.Kind == "lodge" ? 1 : 0 });
            bool hasBase = PanoramaRoads.BaseAnchor(ref lifts, ref bs, out float2 baseAt);
            var w = new List<World>();
            int baseLodge = -1, midHut = -1;
            float best = float.MaxValue;
            for (int i = 0; i < s.Buildings.Count; i++)
            {
                BuildingIn b = s.Buildings[i];
                string n = b.Name ?? "";
                float d = hasBase ? math.distance(new float2(b.X, b.Z), baseAt) : -1f;
                int facts = 0, kind = Pictos.KindResort;
                if (n.Contains("School"))
                    facts = FS;
                else if (n.Contains("Patrol"))
                    facts = FA;
                else if (n == "Tickets")
                    facts = FT;
                else if (n.Contains("Motel"))
                {
                    facts = FL;
                    kind = Pictos.KindVanilla;
                }
                else if (b.Kind == "lodge" && !n.Contains("Gate"))
                {
                    facts = FF | (d >= 0f && d <= Pictos.BaseRowM ? FT : 0);
                    if (d >= 0f && d < best)
                    {
                        best = d;
                        baseLodge = i;
                    }
                    if (n.Contains("Mid") && midHut < 0)
                        midHut = i;
                }
                if (facts != 0)
                    w.Add(new World { Kind = kind, Facts = facts, Building = i, DistM = d, Dx = float.NaN, Dy = float.NaN });
            }
            if (baseLodge >= 0)
            {
                // synthetic: a free lot and a paid lot by the base lodge, a bus stop at its door
                w.Add(new World { Kind = Pictos.KindParking, Facts = Pictos.FactParking, Spaces = 140, Building = baseLodge, DistM = best, Dx = -60f, Dy = 18f });
                w.Add(new World { Kind = Pictos.KindParking, Facts = Pictos.FactParking | Pictos.FactPaid, Spaces = 60, Building = baseLodge, DistM = best, Dx = 70f, Dy = 22f });
                w.Add(new World { Kind = Pictos.KindTransit, Facts = FB, Building = baseLodge, DistM = best, Dx = 8f, Dy = 4f });
            }
            if (midHut >= 0 && s.Buildings.Count < 20)
                w.Add(new World { Kind = Pictos.KindVanilla, Facts = FR, Building = midHut, DistM = 900f, Dx = float.NaN, Dy = float.NaN });   // synthetic restroom in the mid hut (Ash Flat): one row with its food
            return w;
        }

        /// <summary>The glyph mask the key names (every stub record, seen or not: the trigger frame's knowledge) and the lot spaces.</summary>
        public static int KeyMask(Scene s, out int lotSpaces)
        {
            int mask = 0;
            lotSpaces = 0;
            foreach (World r in WorldOf(s))
            {
                if ((r.Facts & Pictos.FactParking) != 0)
                {
                    mask |= 1 << ((r.Facts & Pictos.FactPaid) != 0 ? Pictos.PaidParking : Pictos.Parking);
                    lotSpaces += (int)r.Spaces;
                }
                else
                    mask |= r.Facts & ((1 << Pictos.BuildingGlyphs) - 1);
            }
            return mask;
        }

        /// <summary>The overlay records (Pictos.OvStride, map units) of a painted scene: a stub record shows where its building's box shows.</summary>
        public static HFloats OverlayOf(Scene s, HFloats lines)
        {
            var box = new Dictionary<int, float4>();
            for (int i = 0; i + 2 < lines.Count; i += 3 + 3 * (int)lines.Get(i + 2))
                if ((int)lines.Get(i) == PanoramaPasses.LineBox && (int)lines.Get(i + 2) >= 4 && ((int)lines.Get(i + 5) & PanoramaPasses.FlagVisible) != 0)
                {
                    float ax = lines.Get(i + 3), ay = lines.Get(i + 4), bx = lines.Get(i + 9), by = lines.Get(i + 10);
                    box[(int)lines.Get(i + 1)] = new float4(math.min(ax, bx), math.min(ay, by), math.max(ax, bx), math.max(ay, by));
                }
            var ov = HFloats.New();
            foreach (World r in WorldOf(s))
            {
                bool vis = box.TryGetValue(r.Building, out float4 b);
                float x = vis ? (b.x + b.z) * 0.5f : 0f, y = vis ? b.y : 0f;
                if (vis && !float.IsNaN(r.Dx))
                {
                    x = math.clamp(x + r.Dx, 4f, TrailMapRules.MapUnits - 4f);
                    y = math.clamp(b.w + r.Dy, 4f, TrailMapRules.MapUnits - 4f);
                }
                ov.Add(r.Kind); ov.Add(x); ov.Add(y); ov.Add(r.Facts); ov.Add(r.Spaces); ov.Add(vis ? 1f : 0f); ov.Add(r.DistM);
            }
            return ov;
        }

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
            var lifts = Poster.LiftSegments(r.Lines, r.W, r.PaintH);
            var trailAll = new List<float4>();
            for (int i = 0; i + 2 < r.Lines.Count; i += 3 + 3 * (int)r.Lines.Get(i + 2))
            {
                int kind = (int)r.Lines.Get(i), n = (int)r.Lines.Get(i + 2);
                if (kind == PanoramaPasses.LineBox && n >= 4 && ((int)r.Lines.Get(i + 5) & PanoramaPasses.FlagVisible) != 0)
                {
                    float ax = r.Lines.Get(i + 3) * sx, ay = r.Lines.Get(i + 4) * sy, bx = r.Lines.Get(i + 9) * sx, by = r.Lines.Get(i + 10) * sy;
                    roofs.Add(new float4(math.min(ax, bx), math.min(ay, by), math.max(ax, bx), math.max(ay, by)));
                }
                if (kind == PanoramaPasses.LineTrail)
                    for (int k = 0; k + 1 < n; k++)
                    {
                        int a = i + 3 + 3 * k, b = a + 3;
                        if (((int)r.Lines.Get(a + 2) & PanoramaPasses.FlagVisible) != 0 && ((int)r.Lines.Get(b + 2) & PanoramaPasses.FlagVisible) != 0)
                            trailAll.Add(new float4(r.Lines.Get(a) * sx, r.Lines.Get(a + 1) * sy, r.Lines.Get(b) * sx, r.Lines.Get(b + 1) * sy));
                    }
            }
            List<float2> ends = Poster.LiftEnds(r.Lines, r.W, r.PaintH);
            PosterRules.Lettering lt = PosterRules.LetteringOf(r.PaintH);
            var why = new List<string>();
            int nb = 0, bad = 0, glyphs = 0;
            var shownIds = new SortedSet<int>();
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
                foreach (float4 b in roofs)
                    if (c.x + h.x > b.x && c.x - h.x < b.z && c.y + h.y > b.y && c.y - h.y < b.w) { bad++; why.Add($"{at}: on a painted roof"); break; }
                foreach (float2 e in ends)
                {
                    float2 near = math.clamp(e, c - h, c + h);
                    if (math.distance(near, e) < lt.NamePx * PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.StationShare - 0.5f) { bad++; why.Add($"{at}: on a station"); break; }
                }
                float ax = p.Get(k + 9), ay = p.Get(k + 10);
                if (ax >= 0f)
                {
                    float2 a = new float2(ax, ay), e = math.clamp(a, c - h, c + h);
                    int cross = 0;
                    foreach (float4 sg in trailAll)
                        if (Cross(a, e, sg.xy, sg.zw)) cross++;
                    if (cross > PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.LeaderMaxCross) { bad++; why.Add($"{at}: its leader crosses {cross} trail lines"); }
                }
            }
            info($"PB-badge {tag} {name}: {nb} badge rows placed ({rows} building rows, {lots} P badges, {glyphs} glyphs: {string.Join(" ", shownIds)}), {dropped} dropped");
            check(nb > 0, "PB-badge", $"{tag} {name}: the stub's places show at least one badge row ({nb})");
            check(bad == 0, "PB-badge", $"{tag} {name}: every badge row is off the names, the lines, the stations, the roofs and the edge; at most {Pictos.RowMax} glyphs; leaders cross at most one line ({bad}{(bad > 0 ? ": " + string.Join("; ", why) : "")})");
            check(rows <= Pictos.PosterRows && lots <= Pictos.PosterLots && rows + lots == nb, "PB-badge", $"{tag} {name}: caps {Pictos.PosterRows} rows and {Pictos.PosterLots} P badges ({rows}, {lots})");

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

        /// <summary>--harness: places-SCENE.js, the panel's merged rows of the stub (contract 85 `panoPlaces` in the binding's shape:
        /// TrailMapPlace, map units, merged at Pictos.MergeShare times the panel badge side, PanelSideU) and the lot spaces, for the harness
        /// panorama view. T353b's HarnessExport writes panoPlaces into panorama-SCENE.js at the merge; this file then goes.</summary>
        public static string HarnessJs(Scene s, HFloats lines, string dir, string tag)
        {
            HFloats ov = OverlayOf(s, lines), rows = HFloats.New(), scratch = HFloats.New();
            Pictos.MergeRows(ref ov, 1f, 1f, Pictos.MergeShare * PanelSideU, ref rows, ref scratch);
            KeyMask(s, out int lotSpaces);
            var js = new System.Text.StringBuilder("// Generated by tests/PanoramaBatch --harness (do not edit): the place rows of the panorama-" + tag +
                ".png build (T353c stub records, see tests/PanoramaBatch/Places.cs).\nwindow.SkiPlaces = window.SkiPlaces || {};\nwindow.SkiPlaces[\"" + tag +
                "\"] = {\n  \"panoPlaces\": [\n");
            int n = 0;
            for (int i = 0; i + Pictos.RowStride - 1 < rows.Count; i += Pictos.RowStride, n++)
                js.Append(n > 0 ? ",\n" : "").Append(FormattableString.Invariant(
                    $"    {{ \"x\": {rows.Get(i):F0}, \"y\": {rows.Get(i + 1):F0}, \"facts\": {(int)rows.Get(i + 2)}, \"spaces\": {rows.Get(i + 3):F0}, \"members\": {(int)rows.Get(i + 4)}, \"kind\": {(int)rows.Get(i + 5)}, \"rank\": {(int)rows.Get(i + 7)} }}"));
            js.Append($"\n  ],\n  \"lotSpaces\": {lotSpaces},\n  \"streetSpaces\": 0\n}};\n");
            File.WriteAllText(Path.Combine(dir, $"places-{tag}.js"), js.ToString());
            return $"places-{tag}.js ({n} rows, {lotSpaces} lot spaces)";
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
