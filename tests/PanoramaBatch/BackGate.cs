// T352f (docs research 1.1 T352F-REPORT): the view and the back side.
// - PB-az: the game's own azimuth scan (PanoramaWork.ScanAzimuth: ScanSteps views at ScanPx, Poster.GameAzimuth) picks the host's view
//   (Renderer.ScanAzimuths, PR-4: the first highest score), or a view the host scores within 1 % of its best, on every scene. The 1.1 P1
//   rule (the lifts' summed direction, snapped) is reported beside it: on the back bowl its lifts cancel and it looked sideways.
// - PB-back: the hidden set (PanoramaWork.HiddenSet) on the rendered poster (Poster.ExportTests' "poster" case). The back bowl has a back
//   side, the poster carries the inset, its own view shows at least InsetMinShare of the back set's trail length, its heading names the
//   face the inset shows, its arrow starts on the painting; a scene with no back side (Ash Flat) carries none. The pair's memory: the inset's
//   painting with the poster's canvas stays under the main painting's working memory (the game paints the inset after the main painting's
//   buffers went back), so the inset never raises the export's peak (PT-15, ExportPeakBudgetMb).
// Today's main has no scan, no hidden set and no inset: PB-az and PB-back fail there (the back bowl's 1.1 view is the lifts' sum).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class BackGate
    {
        /// <summary>The inset's own view shows at least this share of the back set's trail length.</summary>
        public const float InsetMinShare = 0.80f;

        /// <summary>The back bowl's inset looks at another face: its view turns at least this far from the main view (a sanity floor; the
        /// share above is the real test).</summary>
        public const float OtherFaceDeg = 90f;

        public static void Run(Scene scene, string tag, Action<bool, string, string> check, Action<string> info)
        {
            bool bowl = scene.Name == BackFixtures.BowlName;
            // PB-az
            Prepared prep = Prepared.Of(scene);
            List<ViewResult> scan = Renderer.ScanAzimuths(prep, PanoramaPasses.ScanPx, PanoramaPasses.ScanPx, PanoramaPasses.ScanSteps);
            ViewResult best = scan[0];
            foreach (ViewResult v in scan)
                if (v.Score > best.Score)
                    best = v;
            float port = Poster.GameAzimuth(scene), lifts = Poster.LiftAzimuth(scene);
            int pi = (int)math.round(port / (360f / PanoramaPasses.ScanSteps)) % PanoramaPasses.ScanSteps;
            float atPort = scan[pi].Score;
            check(port == best.V.AzDeg || atPort >= best.Score - math.abs(best.Score) * 0.01f, "PB-az",
                $"{tag}: the game's scan picks the host's view (game {port:F0} deg scored {atPort:F1}, host {best.V.AzDeg:F0} deg scored {best.Score:F1}; the 1.1 lift-sum rule said {lifts:F0} deg)");
            Hysteresis(scene, tag, port, scan, check, info);

            // PB-back
            Poster.Result r = Poster.LastPoster;
            if (r == null)
            {
                info($"SKIP PB-back {tag}: no poster rendered (no game fonts)");
                return;
            }
            float[] h = r.Hidden ?? new float[0];
            int nt = h.Length >= PanoramaPasses.HiddenHead ? (int)h[5] : 0, nl = h.Length >= PanoramaPasses.HiddenHead ? (int)h[6] : 0;
            var backTrails = new List<string>();
            for (int t = 0; t < nt && t < scene.Trails.Count; t++)
                if (PanoramaPasses.BackTrail(h, t))
                    backTrails.Add(scene.Trails[t].Name);
            var backLifts = new List<string>();
            for (int l = 0; l < nl && l < scene.Lifts.Count; l++)
                if (PanoramaPasses.BackLift(h, l))
                    backLifts.Add(scene.Lifts[l].Name);
            info($"PB-back {tag}: view {r.AzDeg:F0} deg hides {r.HiddenShare * 100f:F1} % of the trail length, {r.LowTrails} trail(s) under {PanoramaPasses.BackLowShare * 100f:F0} % visible: " +
                 $"back side {(r.Back != 0 ? "yes" : "no")}; back set {backTrails.Count} trails ({string.Join(", ", backTrails)}), {backLifts.Count} lifts ({string.Join(", ", backLifts)})");
            bool wantBack = r.HiddenShare > PanoramaPasses.BackHiddenShare || r.LowTrails >= PanoramaPasses.BackLowCount;
            check((r.Back != 0) == wantBack, "PB-back", $"{tag}: the back flag follows the rule (hidden {r.HiddenShare * 100f:F1} % > {PanoramaPasses.BackHiddenShare * 100f:F0} % or {r.LowTrails} >= {PanoramaPasses.BackLowCount} low trails)");
            if (bowl)
            {
                check(r.Back != 0 && backTrails.Count >= 3, "PB-back", $"{tag}: the back bowl has a back side with its other face's trails ({backTrails.Count})");
                // fix round (M2): a trail hidden in its own gully on the face the view shows falls toward the view: it stays out of the set
                check(!backTrails.Contains("North Couloir"), "PB-back", $"{tag}: North Couloir (in its gully on the face the main view shows) is not in the back set");
                // fix round (M1, M8): the back set carries the back trails' lifts
                check(backLifts.Count >= 1, "PB-back", $"{tag}: the back set has at least one lift ({backLifts.Count}: {string.Join(", ", backLifts)})");
                Keeper(h, scene, tag, check, info);
            }
            if (scene.Name == "fixture-ashflat")
                check(r.Back == 0 && r.Inset == null, "PB-back", $"{tag}: Ash Flat (every trail in view) has no back side and no inset");
            if (r.Back == 0)
            {
                check(r.Inset == null, "PB-back", $"{tag}: no back side, no inset");
                return;
            }
            if (r.Inset == null)
            {
                check(!bowl, "PB-back", $"{tag}: a back side but no inset (no free corner, or an empty back set)");
                return;
            }
            Poster.InsetResult ins = r.Inset;
            float shows = 1f - ins.HiddenShare;
            check(shows >= InsetMinShare, "PB-back", $"{tag}: the inset's own view ({ins.AzDeg:F0} deg) shows {shows * 100f:F1} % of the back set's trail length (at least {InsetMinShare * 100f:F0} %)");
            string face = Poster.SideNames[PosterRules.SideIndex(ins.AzDeg)];
            check(ins.Heading == face, "PB-back", $"{tag}: the heading names the face the inset shows ({ins.Heading}; view {ins.AzDeg:F0} deg)");
            if (bowl)
                check(math.abs(((ins.AzDeg - r.AzDeg) % 360f + 540f) % 360f - 180f) >= OtherFaceDeg, "PB-back", $"{tag}: the back bowl's inset looks at another face (inset {ins.AzDeg:F0} deg, main {r.AzDeg:F0} deg, at least {OtherFaceDeg:F0} deg apart: {ins.Heading})");
            bool arrowOk = ins.ArrowFrom.x >= 0f && ins.ArrowFrom.x <= r.W && ins.ArrowFrom.y >= 0f && ins.ArrowFrom.y <= r.PaintH;
            check(arrowOk || ins.ArrowFrom.x < 0f, "PB-back", $"{tag}: the arrow starts on the painting ({ins.ArrowFrom.x:F0}, {ins.ArrowFrom.y:F0}; -1 = no shared top in view)");
            if (bowl)
                check(arrowOk, "PB-back", $"{tag}: the arrow starts at the shared top ({ins.ArrowFrom.x:F0}, {ins.ArrowFrom.y:F0})");
            PosterRules.InsetLayout lay = ins.Lay;
            bool inside = lay.X >= 0f && lay.Y >= 0f && lay.X + lay.W <= r.W && lay.Y + lay.H <= r.PaintH;
            bool offCart = !r.CartouchePlaced || lay.X >= r.Cartouche.x + r.Cartouche.z || lay.X + lay.W <= r.Cartouche.x || lay.Y >= r.Cartouche.y + r.Cartouche.w || lay.Y + lay.H <= r.Cartouche.y;
            bool offComp = lay.X >= r.Compass.x + r.Compass.z || lay.X + lay.W <= r.Compass.x || lay.Y >= r.Compass.y + r.Compass.w || lay.Y + lay.H <= r.Compass.y;
            check(inside && offCart && offComp, "PB-back", $"{tag}: the inset ({lay.X:F0}, {lay.Y:F0}, {lay.W:F0} x {lay.H:F0}) sits in the painting, off the cartouche and the compass");
            int under = 0;
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            for (int k = 0; k + S - 1 < r.Placements.Count; k += S)
            {
                float cx = r.Placements.Get(k + 2), cy = r.Placements.Get(k + 3), w = r.Placements.Get(k + 4), hh = r.Placements.Get(k + 5);
                if (cx + w * 0.5f > lay.X && cx - w * 0.5f < lay.X + lay.W && cy + hh * 0.5f > lay.Y && cy - hh * 0.5f < lay.Y + lay.H)
                    under++;
            }
            check(under == 0, "PB-back", $"{tag}: no main label under the inset ({under})");
            // fix round (M7): the arrow's corridor is reserved before the names: no placed label touches the arrow
            int onArrow = 0;
            if (PosterRules.ArrowPath(lay, ins.ArrowFrom, out float2 a0, out float2 a1))
                for (int k = 0; k + S - 1 < r.Placements.Count; k += S)
                {
                    float cx = r.Placements.Get(k + 2), cy = r.Placements.Get(k + 3), w = r.Placements.Get(k + 4), hh = r.Placements.Get(k + 5);
                    float len = math.distance(a0, a1);
                    for (float t = 0f; t <= len; t += 4f)
                    {
                        float2 p = math.lerp(a0, a1, len > 0f ? t / len : 0f);
                        if (math.abs(p.x - cx) < w * 0.5f && math.abs(p.y - cy) < hh * 0.5f)
                        {
                            onArrow++;
                            break;
                        }
                    }
                }
            check(onArrow == 0, "PB-back", $"{tag}: no placed label on the inset's arrow ({onArrow})");
            // fix round (M2): the inset names only trails its own view shows (at least InsetNameShare of each)
            var unseen = new List<string>();
            for (int i = 0; i < ins.Scene.Trails.Count; i++)
                if (ins.TrailNames.Contains(ins.Scene.Trails[i].Name) && PanoramaPasses.TrailShare(ins.Hidden, i) < PanoramaPasses.InsetNameShare)
                    unseen.Add(ins.Scene.Trails[i].Name);
            check(unseen.Count == 0, "PB-back", $"{tag}: the inset names no trail its view shows under {PanoramaPasses.InsetNameShare * 100f:F0} % of ({string.Join(", ", unseen)})");
            // fix round (M1, M8): the back bowl's inset carries its lifts, named
            if (bowl)
                check(ins.Lifts >= 1 && ins.LiftNames.Count >= 1, "PB-back", $"{tag}: the inset carries {ins.Lifts} lift(s), {ins.LiftNames.Count} named ({string.Join(", ", ins.LiftNames)})");
            long canvas = (long)r.W * r.H * 4;
            const double mb = 1048576.0;
            check(ins.PaintBytes + canvas <= r.PaintBytes, "PB-back",
                $"{tag}: the pair's peak (inset painting {ins.PaintBytes / mb:F0} MB + the poster canvas {canvas / mb:F0} MB) stays under the main painting's {r.PaintBytes / mb:F0} MB (the inset never raises the export's peak; budget {PosterRules.ExportPeakBudgetMb} MB)");
            info($"PB-back {tag}: inset {ins.Lay.PicW} x {ins.Lay.PicH} \"{ins.Heading}\", {ins.Trails} trails, {ins.Lifts} lifts, names {ins.Placed} placed ({string.Join(", ", ins.TrailNames)}; lifts {string.Join(", ", ins.LiftNames)}), " +
                 $"{ins.Dropped} dropped, plates {ins.Discs}; paint {ins.Ms:F0} ms (main {r.PaintMs:F0} ms)");
        }

        /// <summary>PB-az fix round (M6): the scan's hysteresis on the port (PanoramaWork.ScanAzimuth with PrevAz): the best view given as the
        /// last one stays; the host's worst view given as the last one gives way to the best; a small trail edit (one trail's inner points moved
        /// EditM) with the original view as the last one keeps it.</summary>
        private const float EditM = 6f;

        private static void Hysteresis(Scene scene, string tag, float port, List<ViewResult> scan, Action<bool, string, string> check, Action<string> info)
        {
            ViewResult worst = scan[0];
            foreach (ViewResult v in scan)
                if (v.Score < worst.Score)
                    worst = v;
            float same = Scan(scene, port, true, out _);
            float away = Scan(scene, worst.V.AzDeg, true, out _);
            check(same == port && away == port, "PB-az",
                $"{tag}: hysteresis: the last view {port:F0} deg (the best) stays ({same:F0}); the worst view {worst.V.AzDeg:F0} deg as the last one gives way to the best ({away:F0})");
            // the edit: the longest trail's inner points moved EditM east
            var all = new bool[scene.Trails.Count];
            var allL = new bool[scene.Lifts.Count];
            for (int i = 0; i < all.Length; i++) all[i] = true;
            for (int i = 0; i < allL.Length; i++) allL[i] = true;
            Scene edit = scene.Subset(all, allL, null);
            int longest = -1;
            for (int t = 0; t < edit.Trails.Count; t++)
                if (longest < 0 || edit.Trails[t].Pts.Length > edit.Trails[longest].Pts.Length)
                    longest = t;
            if (longest < 0)
                return;
            float2[] pts = (float2[])edit.Trails[longest].Pts.Clone();
            for (int i = 1; i + 1 < pts.Length; i++)
                pts[i] += new float2(EditM, 0f);
            edit.Trails[longest].Pts = pts;
            float fresh = Scan(edit, 0f, false, out float freshScore), kept = Scan(edit, port, true, out float keptScore);
            check(kept == port, "PB-az", $"{tag}: hysteresis: after a {EditM:F0} m edit of {edit.Trails[longest].Name} the view stays at {port:F0} deg ({kept:F0}; scored {keptScore:F1}, a fresh scan picks {fresh:F0} deg at {freshScore:F1})");
        }

        /// <summary>The port's scan (PanoramaWork.ScanAzimuth as the frame step runs it), with the last view when given.</summary>
        private static float Scan(Scene s, float prev, bool hasPrev, out float score)
        {
            var wk = Parity.Work(s);
            var st = new PanoramaState { Framing = Renderer.Framing, AzAuto = 1, Width = PanoramaPasses.ScanPx, Height = PanoramaPasses.ScanPx, PrevAz = prev, HasPrev = hasPrev ? 1 : 0 };
            wk.Prepare(ref st);
            wk.ScanAzimuth(ref st);
            score = st.AzScore;
            return st.AzDeg;
        }

        /// <summary>PB-keep fix round (H1): the Back side set's keeper (BackSideKeeper, the game's PanoramaSystem state) on the bowl's hidden
        /// set: the chip shows for the area that found the back side only; another area drops the set; a Back request on new geometry is not
        /// fresh (the main hidden set is rebuilt first) and the rebuilt set carries a trail drawn on the back face; a set with no back side any
        /// more turns the drawn view to Panorama; the drawn view is Back only for a Back build of the current area; a free drops the set.</summary>
        private static void Keeper(float[] h, Scene scene, string tag, Action<bool, string, string> check, Action<string> info)
        {
            var k = new BackSideKeeper();
            int nt = (int)h[5], nl = (int)h[6];
            var tk = new List<long>();
            var lk = new List<long>();
            for (int t = 0; t < nt; t++) tk.Add(BackSideKeeper.Key(t + 1, 1));
            for (int l = 0; l < nl; l++) lk.Add(BackSideKeeper.Key(1000 + l, 1));
            long areaA = BackSideKeeper.Key(7, 1), areaB = BackSideKeeper.Key(8, 1), geo1 = 11, geo2 = 12, geo3 = 13;
            const int Pano = BackSideKeeper.ViewPanorama, Back = BackSideKeeper.ViewBack;
            k.MainBuilt(areaA, geo1, true, h, tk, lk);
            k.MainShown(areaA);
            bool chip = k.HasBackSide(areaA) && !k.HasBackSide(areaB) && k.DrawnView(areaA) == Pano;
            k.BackBuilt(areaA);
            bool drawn = k.DrawnView(areaA) == Back && k.DrawnView(areaB) == Pano;
            check(chip && drawn, "PB-keep", $"{tag}: the chip shows for the area that found the back side only ({k.SetCount} in the set); the drawn view is Back only for its Back build");
            bool switched = k.AreaIs(areaB);
            check(switched && !k.HasBackSide(areaA) && !k.HasBackSide(areaB) && k.DrawnView(areaA) == Pano && k.SetCount == 0 && !k.AreaIs(areaB), "PB-keep",
                $"{tag}: another area drops the set: no chip, the drawn view is Panorama for both areas");
            k.MainBuilt(areaA, geo1, true, h, tk, lk);
            k.BackBuilt(areaA);
            bool stale = k.Fresh(areaA, geo1) && !k.Fresh(areaA, geo2) && !k.Fresh(areaB, geo1);
            // a trail drawn on the back face: one more trail slot, falling away and hidden
            var h2 = new List<float>();
            for (int i = 0; i < PanoramaPasses.HiddenHead + nt; i++) h2.Add(h[i]);
            h2.Add(0.05f);
            for (int i = PanoramaPasses.HiddenHead + nt; i < h.Length; i++) h2.Add(h[i]);
            h2[5] = nt + 1;
            var tk2 = new List<long>(tk) { BackSideKeeper.Key(nt + 1, 1) };
            k.MainBuilt(areaA, geo2, true, h2.ToArray(), tk2, lk);
            check(stale && k.Fresh(areaA, geo2) && k.InSet(tk2[nt]) && k.DrawnView(areaA) == Back, "PB-keep",
                $"{tag}: a Back request on new geometry is not fresh; the refreshed set carries the new back-face trail and the Back side stays drawn");
            // the back trails deleted: every trail faces the view, no lift flagged, no back flag
            var h3 = (float[])h.Clone();
            h3[0] = 0f;
            for (int t = 0; t < nt; t++) h3[PanoramaPasses.HiddenHead + t] = PanoramaPasses.TrailFacing + 1f;
            for (int l = 0; l < nl; l++) h3[PanoramaPasses.HiddenHead + nt + l] = 0f;
            k.MainBuilt(areaA, geo3, false, h3, tk, lk);
            check(k.NoBackSide(areaA) && !k.HasBackSide(areaA) && k.DrawnView(areaA) == Pano, "PB-keep",
                $"{tag}: with the back trails gone the area has no back side: no chip, the drawn view is Panorama (the hub turns its view to Panorama)");
            k.MainBuilt(areaA, geo1, true, h, tk, lk);
            k.Clear();
            check(!k.HasBackSide(areaA) && !k.Fresh(areaA, geo1) && k.DrawnView(areaA) == Pano, "PB-keep", $"{tag}: a free (Release) drops the set");
        }
    }
}
