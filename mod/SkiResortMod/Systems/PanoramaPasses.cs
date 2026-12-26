// PanoramaPasses.cs - the painted panorama's orchestration as pure passes.
// The PanoramaBatch host (tests/PanoramaBatch Render.cs, Prepared) runs every pass over float[] on one thread. This file is the same orchestration
// over caller-owned buffers (struct generics, no allocation, no exceptions, no managed arrays), so the Burst jobs of PanoramaSystem and
// the host's parity test (tests/PanoramaBatch/Parity.cs) run the SAME code: PB-P1 renders a small view with both and requires equal
// pixels. Every per-pixel / per-cell / per-stroke rule is a PanoramaRules call; this file owns loops, buffers and scene preparation.
// Each method mirrors the host function of the same name (Prepared.Build, BuildRaster, SuppressTrees, BuildCover, AddFillers,
// BuildValley, ComputeBuildingK, Renderer.Frame / FrameAt, SunSide, March, LightGrid.Build, Shade, SynthRidges, SwathEdges, ForestMass,
// ForegroundGroups, Strokes, ForegroundWash, LiftLines, Labels.BakeLines / LiftGeometry, PaperPass). A look change in the host's
// orchestration is ported here 1:1; the parity test fails until it is. Per-row / per-column methods are what the parallel jobs call
// (one index each, no shared writes).
// P1 addition with no host twin: the overlay for the hub (Overlay: trail spines, lift support tops and the summit / base points in map
// units with visibility bits; the hub places the text on them, the lines are baked).
// Never saved: nothing here touches save data. Unity.Mathematics only (plus the two pure rule classes).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaPasses
    {
        // ---- buffers ------------------------------------------------------------------------------------------------------------------

        /// <summary>A growable float buffer: a NativeList (single jobs) or its deferred array (parallel jobs) in the game, a float[] with a
        /// count in the host. Resize sets the count; the contents after a Resize are undefined (every pass fills what it reads). Release
        /// gives the memory back and leaves an empty buffer (PanoramaPlan.ReleaseAfter: no later stage reads it; the host's empty
        /// array throws if one does). An array view's Release does nothing (it owns no memory).</summary>
        public interface IFloats : TrailMapRules.IFloatGrid
        {
            int Count { get; }
            void Add(float v);
            void Clear();
            void Resize(int n);
            void Release();
        }

        /// <summary>A growable list of records (the same backends as IFloats).</summary>
        public interface IItems<T> where T : struct
        {
            T Get(int i);
            void Set(int i, T v);
            int Count { get; }
            void Add(T v);
            void Clear();
            void Resize(int n);
            void Release();
        }

        /// <summary>The RGB float image (PanoramaRules.IColorBuffer) with a size.</summary>
        public interface IColors : PanoramaRules.IColorBuffer
        {
            int Count { get; }
            void Resize(int n);
            void Release();
        }

        // ---- constants (the host's, Render.cs / Prepared) -------------------------------------------------------------------------------

        public const float RasterCellM = 2f, RasterPadM = 160f;
        /// <summary>P1: the trail raster's cells per side at most (the host's fixed 2 m cell over a 5 km box would be 6.5 M cells, about
        /// 100 MB); content under about 2.2 km across keeps 2 m, so the host, the fixture and the Corwen scene are unchanged (PB-P1).</summary>
        public const int RasterMaxCells = 1280;
        public const float StationOffsetM = 9f, ContentNearM = 200f, ValleyRadiusM = 640f;
        public const float TopShare = 0.10f, BottomShare = 0.93f, SideShare = 0.045f;
        /// <summary>The content's bottom share: BottomShare, or PanoramaRoads.BottomShareRoads with a road in the foreground band.</summary>
        public static float BottomShareOf(int roadBand) => roadBand != 0 ? PanoramaRoads.BottomShareRoads : BottomShare;

        /// <summary>The same for a picture that may keep its foot free (PanoramaState.Bottom).</summary>
        public static float BottomShareOf(in PanoramaState st) => st.Bottom > 0f ? st.Bottom : BottomShareOf(st.RoadBand);
        public static float TopShareOf(in PanoramaState st) => st.Sky <= 0f ? TopShare : st.Flat != 0 ? FlatSky : st.Sky;
        /// <summary>The flat view: up to this relief (m), its sky, the depth (m) its pitch eases out in, the height share the far plain may take.</summary>
        public const float FlatReliefM = 110f, FlatSky = 0.33f, FlatRampM = 160f, FlatFarShare = 0.05f;
        public const float SummitSideM = 300f, SummitEdgeShare = 0.12f, FrontPitchMaxDeg = 50f, VisTolM = 10f;
        public const float FarBandShare = 0.22f, SkyMarginShare = 0.05f;
        /// <summary>The azimuth scan (the host's PR-4 table): ScanSteps azimuths 360 / ScanSteps degrees apart, each framed and
        /// marched at ScanPx x ScanPx.</summary>
        public const int ScanSteps = 24, ScanPx = 256;
        /// <summary>The scene has a back side when the view hides over BackHiddenShare of the trail length, or BackLowCount trails
        /// or more each show under BackLowShare of their length. A trail under BackSetShare visible that falls away from the view (its bottom
        /// farther along the view's heading than its top: the other face, not a trail hidden in its own gully on this one) belongs to the back
        /// set; so does a lift whose line the view hides over half of, or whose base station it
        /// hides, and the lift whose top is nearest a back trail's top (its way up: an inset of trails with no lift is no trail map).</summary>
        public const float BackHiddenShare = 0.15f, BackLowShare = 0.30f, BackSetShare = 0.50f;
        public const int BackLowCount = 2;
        /// <summary>OvHidden's head: back flag, hidden share, low trail count, arrow x, arrow y (map units, -1 none), trail count, lift count.
        /// Then one slot per trail: its visible share when it falls away from the view, TrailFacing + its visible share when it falls toward
        /// the view (never in the back set). Then one slot per lift: LiftHiddenFlag (the view hides it), LiftServesFlag (it serves a back
        /// trail and its line shows), 0.</summary>
        public const int HiddenHead = 7;
        public const float TrailFacing = 2f, LiftHiddenFlag = 1f, LiftServesFlag = 0.75f;

        /// <summary>Is trail t in the back set of an OvHidden copy (h)?</summary>
        public static bool BackTrail(float[] h, int t) => h != null && h.Length >= HiddenHead && t >= 0 && t < (int)h[5] && HiddenHead + t < h.Length
                                                           && h[HiddenHead + t] < BackSetShare;

        /// <summary>Trail t's visible share in the view of an OvHidden copy (h); 1 when h has no slot for it.</summary>
        public static float TrailShare(float[] h, int t)
        {
            if (h == null || h.Length < HiddenHead || t < 0 || t >= (int)h[5] || HiddenHead + t >= h.Length)
                return 1f;
            float v = h[HiddenHead + t];
            return v >= TrailFacing ? v - TrailFacing : v;
        }

        /// <summary>Is lift l in the back set of an OvHidden copy (h)?</summary>
        public static bool BackLift(float[] h, int l) => LiftSlot(h, l) > 0.5f;

        /// <summary>Does the view of an OvHidden copy (h) hide lift l (its line over half, or its base station)?</summary>
        public static bool LiftHidden(float[] h, int l) => LiftSlot(h, l) > 0.9f;

        private static float LiftSlot(float[] h, int l) => h != null && h.Length >= HiddenHead && l >= 0 && l < (int)h[6] && HiddenHead + (int)h[5] + l < h.Length
                                                           ? h[HiddenHead + (int)h[5] + l] : 0f;

        /// <summary>A rescan keeps the area's last view while that view scores within this share of the best, so a
        /// small trail edit cannot turn the view (and with it the compass and every label).</summary>
        public const float AzKeepShare = 0.03f;

        /// <summary>An inset names a trail only when its own view shows at least this share of it (never a name on a ridge
        /// with a leader to a trail the inset cannot show).</summary>
        public const float InsetNameShare = 0.50f;

        /// <summary>The cells of a picture's ground map (PanoramaWork.GroundMap): what of the background is worth seeing.</summary>
        public const int GroundCols = 96, GroundRows = 64;
        public const float GroundWater = 0.4f;

        public const float StationRopeM = 9f;
        public const int LightStride = 7;
        /// <summary>The light grids' cells per side at most (LightGrid.Build: extent / 640 main, / 320 backdrop): the parallel jobs are
        /// scheduled over this many rows and the rows past the grid return at once.</summary>
        public const int LightMainMaxRows = 642, LightBackMaxRows = 322, RasterMaxRows = RasterMaxCells + 2;
        /// <summary>Overlay line kinds and point flags (OvLines records; bindings.ts TrailMapPanoLine).</summary>
        public const int LineTrail = 0, LineLift = 1, FlagVisible = 1, FlagOpen = 2;
        /// <summary>A printed lift line stops at this point without a station (PanoramaState.Print): the lift runs on.</summary>
        public const int FlagCut = 4;
        /// <summary>A named road (index PanoramaRoads.LineIndex: name x 4 + road kind; flags: visible) and a painted building's screen box
        /// (index the building, four corners, flags: visible). The poster and the panel set road names on LineRoad and keep callouts off LineBox.</summary>
        public const int LineRoad = 2, LineBox = 3;
        /// <summary>A painted lot's LineBox index (negative; a building box's index is its building's, 0 and up).</summary>
        public static int LotBoxIndex(int place) => -1 - place;
        /// <summary>Spot kinds (OvSpots records; bindings.ts): the summit, the base; a secondary peak (height only), the lowest trail point (height only).</summary>
        public const int SpotSummit = 0, SpotBase = 1, SpotPeak = 2, SpotLow = 3;
        /// <summary>The poster keeps this many string slots for secondary peaks (their height texts follow the summit and base texts).</summary>
        public const int PeakSlots = 2;
        /// <summary>A trail's spine is sampled every OverlayStepM (m), at most OverlayMaxPts points per trail (longer trails step wider).</summary>
        public const float OverlayStepM = 15f;
        public const int OverlayMaxPts = 120;
        /// <summary>Prepared.SuppressTrees: trees on a building's painted footprint plus this yard (m) are dropped.</summary>
        public const float BuildingYardM = 5f;
        /// <summary>Renderer.FarBand: a real far band under FarBandThin of the height is painted as a range foot, full weight under
        /// it, none from FarBandFull; its crest rises FarBandPeak of the height at most.</summary>
        public const float FarBandThin = 0.045f, FarBandFull = 0.075f, FarBandPeak = 0.04f;
        /// <summary>Renderer.LoneSingles / LoneFactor: open-snow conifers (cover under LoneCover) with no conifer within LoneClumpM
        /// are singles: LoneSingleDrop of them dropped, the rest at LoneSingleScale; every open-snow conifer +-LoneSizeVar in size.</summary>
        public const float LoneCover = 0.2f, LoneClumpM = 25f, LoneSingleDrop = 0.5f, LoneSingleScale = 0.75f, LoneSizeVar = 0.35f;
        /// <summary>Renderer.ForegroundGroups: frame groups only where FgNearNeed live game trees of the group's kind stand within
        /// FgNearM; a bare frame tree is drawn FgBareScale larger than a conifer frame tree of its height.</summary>
        public const float FgNearM = 220f, FgBareScale = 2.2f;
        public const int FgNearNeed = 3;

        // ---- the major roads near the base -----------------------------------------------------------------------------------

        /// <summary>A road edge's curve is sampled every RoadStepM (m), at most RoadMaxSamples per edge and RoadMaxFloats in all. The
        /// road's kind is PanoramaRoads.KindOf (highway rules, else the speed band PanoramaRoads.MajorMps; the old 15.2 m/s rule made every
        /// alley a major road: test slot 7).</summary>
        public const float RoadStepM = 12f;
        public const int RoadMaxSamples = 48, RoadMaxFloats = 60000;
        /// <summary>A named road's overlay line holds at most RoadOverlayMaxPts points; a point under RoadLabelFade of the ink (the
        /// distance fade) carries no name. At most BoxMax building boxes go to the overlay.</summary>
        public const int RoadOverlayMaxPts = 160, BoxMax = 200;
        public const float RoadLabelFade = 0.45f;
        /// <summary>The painted road: it fades by the distance from the resort (PanoramaRoads.FadeK); a stretch more than RoadTunnelM
        /// under the ground is a tunnel; width the projected road width x RoadPxPerM within RoadMinPx..RoadMaxPx (+ RoadHighwayPx for a
        /// highway), at 1024 px wide.</summary>
        public const float RoadTunnelM = 3f;
        public const float RoadPxPerM = 0.35f, RoadMinPx = 1.5f, RoadMaxPx = 2.8f, RoadHighwayPx = 2f;
        /// <summary>Road ribbons (StrokeRoads): one ribbon per road in three strokes over all roads. A light casing
        /// RoadCasingKl x kl px wider than the surface (not under a small road: it reads cleaner bare), the warm gray surface (a small road
        /// RoadSmallShare as wide and RoadSmallAlpha strong), and on a highway a pale center line RoadCenterShare of the surface's width.</summary>
        public const float RoadAlpha = 0.9f, RoadCasingAlpha = 0.85f, RoadSmallAlpha = 0.72f, RoadCenterAlpha = 0.55f;
        public const float RoadCasingKl = 2.2f, RoadSmallShare = 0.7f, RoadCenterShare = 0.2f;
        /// <summary>Road surface (a warm gray, unsaturated: never a trail's color, PB-ribbon), its light casing and the highway's pale center line.</summary>
        public static readonly float3 RoadInk = new float3(138f, 126f, 112f), RoadCasing = new float3(248f, 244f, 235f),
            RoadCenter = new float3(250f, 243f, 222f);
        /// <summary>A free road end (PanoramaRoads.EndFlags) tapers out over RoadTaperKl x kl px (alpha and width),
        /// never a round cap in the snow. M4: no tree stands on a ribbon or a lot: the corridor is the casing plus RoadKeepKl x kl px.</summary>
        public const float RoadTaperKl = 16f, RoadKeepKl = 1.5f, RoadTaperMinW = 0.35f;

        /// <summary>Tapers an inked line's free ends (<paramref name="at"/>: its first point, <paramref name="n"/> points of
        /// InkStride): within <paramref name="lenPx"/> of a free end the fade k (the alpha) falls to 0 and the width to RoadTaperMinW of itself.</summary>
        public static void TaperEnds<TL>(ref TL line, int at, int n, bool startFree, bool endFree, float lenPx) where TL : struct, IFloats
        {
            if (n < 2 || !(lenPx > 0f))
                return;
            for (int e = 0; e < 2; e++)
            {
                if (e == 0 ? !startFree : !endFree)
                    continue;
                float run = 0f;
                for (int k = 0; k < n && run < lenPx; k++)
                {
                    int i = e == 0 ? k : n - 1 - k, o = at + i * PanoramaRules.InkStride;
                    if (k > 0)
                    {
                        int p = at + (e == 0 ? i - 1 : i + 1) * PanoramaRules.InkStride;
                        run += math.distance(new float2(line.Get(o), line.Get(o + 1)), new float2(line.Get(p), line.Get(p + 1)));
                    }
                    float t = math.smoothstep(0f, 1f, math.saturate(run / lenPx));
                    if (line.Get(o + 2) >= 0f)
                        line.Set(o + 2, line.Get(o + 2) * t);
                    line.Set(o + 3, line.Get(o + 3) * (RoadTaperMinW + (1f - RoadTaperMinW) * t));
                }
            }
        }

        /// <summary>The road corridor into the mask (alpha 1, not blended): every ribbon's casing plus RoadKeepKl x kl px.
        /// The tree strokes skip a tree whose foot stands on it.</summary>
        public static void RoadCorridor<TM, TL>(ref TM mask, int w, int h, ref TL line, float kl) where TM : struct, TrailMapRules.IFloatGrid where TL : struct, IFloats
        {
            int4 box = PanoramaRules.InkBoxEmpty;
            for (int at = 0; at + 1 < line.Count; at += 2 + PanoramaRules.InkStride * (int)line.Get(at + 1))
                PanoramaRules.InkCoverScaled(ref mask, w, h, ref line, at + 2, (int)line.Get(at + 1), 1f, 1f, 1f, (RoadCasingKl + RoadKeepKl) * kl, 0f, 0f, ref box);
        }

        // ---- smooth trail lines ---------------------------------------------------------------------------------------------

        /// <summary>A trail's points are resampled every SmoothStepM (m; at most SmoothMaxPts samples, longer trails step wider),
        /// smoothed by repeated [1 2 1] / 4 passes to a Gaussian of SmoothSigmaM, pulled back to at most SmoothKeepM (m) from the true
        /// route (the map stays accurate), polished, then thinned to the fewest points within SmoothTolM (m) of the smooth curve (the raster
        /// cost stays the input's). An open spine keeps its two ends exactly.</summary>
        public const float SmoothStepM = 3f, SmoothTolM = 0.35f;
        public const int SmoothMaxPts = 1024, SmoothSpan = 48, SmoothPolish = 2;

        /// <summary>The smoothing scale (m): half the trail width within 6..14 m; an area outline 8 m.</summary>
        public static float SmoothSigmaM(float widthM, bool loop) => loop ? 8f : math.clamp(0.5f * widthM, 6f, 14f);

        /// <summary>How far (m) a smoothed point may stand from the true route: 8 m, up to 10 m for trails over 23 m wide (0.35 x width); an outline 4 m.
        /// the floor is 8 m: a 3 m cap kept 3-4 m of a narrow trail's wobble, 4-8 px on the poster.</summary>
        public static float SmoothKeepM(float widthM, bool loop) => loop ? 4f : math.clamp(0.35f * widthM, 8f, 10f);

        private static float2 P2<TF>(ref TF a, int i) where TF : struct, IFloats => new float2(a.Get(2 * i), a.Get(2 * i + 1));

        /// <summary>The smooth version of pts[first .. first + n) appended to <paramref name="pts"/>; returns its first index and
        /// its count. The input points stay where they are. <paramref name="a"/> and <paramref name="b"/> are scratch (any content).
        /// Shared by the game (PanoramaWork.SmoothTrails) and the host (Scene.SmoothTrails), so PB-P1 holds.</summary>
        public static int SmoothSpine<TPt, TF>(ref TPt pts, int first, int n, bool loop, float widthM, ref TF a, ref TF b, out int count)
            where TPt : struct, IItems<float2>
            where TF : struct, IFloats
        {
            count = n;
            if (n < 3)
                return first;
            int segs = loop ? n : n - 1;
            float len = 0f;
            for (int i = 0; i < segs; i++)
                len += math.distance(pts.Get(first + i), pts.Get(first + (i + 1) % n));
            if (!(len > SmoothStepM * 4f) || float.IsInfinity(len))
                return first;
            // 1. resample at an even step (a: x, y pairs; for a loop sample m is sample 0 again)
            int m = loop ? (int)math.ceil(len / SmoothStepM) : (int)math.ceil(len / SmoothStepM) + 1;
            m = math.clamp(m, loop ? 8 : 3, SmoothMaxPts);
            float step = loop ? len / m : len / (m - 1);
            a.Resize(2 * m);
            int seg = 0;
            float segStart = 0f;
            float2 p0 = pts.Get(first), p1 = pts.Get(first + 1);
            float segLen = math.distance(p0, p1);
            for (int k = 0; k < m; k++)
            {
                float s = k * step;
                float2 q;
                if (!loop && k == m - 1)
                    q = pts.Get(first + n - 1);
                else
                {
                    while (segStart + segLen < s && seg < segs - 1)
                    {
                        segStart += segLen;
                        seg++;
                        p0 = pts.Get(first + seg);
                        p1 = pts.Get(first + (seg + 1) % n);
                        segLen = math.distance(p0, p1);
                    }
                    q = segLen > 1e-6f ? math.lerp(p0, p1, math.saturate((s - segStart) / segLen)) : p0;
                }
                a.Set(2 * k, q.x);
                a.Set(2 * k + 1, q.y);
            }
            // 2. smooth: b[0 .. 2m) the true route, b[2m .. 4m) a pass's output
            b.Resize(4 * m);
            for (int i = 0; i < 2 * m; i++)
                b.Set(i, a.Get(i));
            float sigma = SmoothSigmaM(widthM, loop) / step, keep = SmoothKeepM(widthM, loop);
            int passes = math.clamp((int)math.round(2f * sigma * sigma), 1, 256);
            for (int pass = 0; pass < passes + SmoothPolish; pass++)
            {
                for (int k = 0; k < m; k++)
                {
                    float x, y;
                    if (!loop && (k == 0 || k == m - 1))
                    {
                        x = a.Get(2 * k);
                        y = a.Get(2 * k + 1);
                    }
                    else
                    {
                        int kp = loop ? (k + m - 1) % m : k - 1, kn = loop ? (k + 1) % m : k + 1;
                        x = 0.25f * a.Get(2 * kp) + 0.5f * a.Get(2 * k) + 0.25f * a.Get(2 * kn);
                        y = 0.25f * a.Get(2 * kp + 1) + 0.5f * a.Get(2 * k + 1) + 0.25f * a.Get(2 * kn + 1);
                    }
                    b.Set(2 * m + 2 * k, x);
                    b.Set(2 * m + 2 * k + 1, y);
                }
                for (int k = 0; k < m; k++)
                {
                    float2 c = new float2(b.Get(2 * m + 2 * k), b.Get(2 * m + 2 * k + 1));
                    if (pass == passes - 1)
                    {
                        // the route keeps: a point that moved more than keep is pulled back toward its true place
                        float2 o = new float2(b.Get(2 * k), b.Get(2 * k + 1)), d = c - o;
                        float dl = math.length(d);
                        if (dl > keep)
                            c = o + d * (keep / dl);
                    }
                    a.Set(2 * k, c.x);
                    a.Set(2 * k + 1, c.y);
                }
            }
            // 3. thin: from each kept point, the farthest later sample whose chord stays within SmoothTolM of every sample between
            int newFirst = pts.Count, last = loop ? m : m - 1, anchor = 0;
            pts.Add(P2(ref a, 0));
            while (anchor < last)
            {
                int j = anchor + 1;
                for (int cand = anchor + 2; cand <= last && cand - anchor <= SmoothSpan; cand++)
                {
                    float2 pa = P2(ref a, anchor), pb = P2(ref a, cand % m);
                    bool ok = true;
                    for (int k = anchor + 1; k < cand && ok; k++)
                        ok = TrailMapRules.DistanceToSegment(P2(ref a, k), pa, pb) <= SmoothTolM;
                    if (!ok)
                        break;
                    j = cand;
                }
                if (j < m)
                    pts.Add(P2(ref a, j));
                anchor = j;
            }
            count = pts.Count - newFirst;
            if (count < (loop ? 3 : 2))
            {
                count = n;
                return first;
            }
            return newFirst;
        }

        // ---- trail junctions ----------------------------------------------------------------------------------------------------

        /// <summary>An open trail's end within JoinTolM (m) of another open trail's true route (and not within JoinTolM of that
        /// trail's ends: an end to end meeting stays as it is) joins it. Its end moves onto the other trail's smooth line, and its last
        /// JoinBendM (at most JoinBendShare of its length) bend into the other's tangent, so the junction has no corner. A join that
        /// would turn more than JoinMaxDeg keeps its corner. The bend is sampled every JoinStepM.</summary>
        public const float JoinTolM = 3f, JoinBendM = 20f, JoinBendShare = 0.4f, JoinMaxDeg = 80f, JoinStepM = 2f, JoinMinLenM = 10f;
        /// <summary>Join records (SmoothAll's <c>joins</c>): per trail end (trail t, end e at 2t + e) the joined trail (-1 none), the
        /// point on its smooth line, the tangent there.</summary>
        public const int JoinStride = 5;

        /// <summary>Every trail smoothed (SmoothSpine) and its junction ends bent (see JoinTolM). New points are appended to
        /// <paramref name="pts"/>; each trail record points at its new points. <paramref name="a"/>, <paramref name="b"/> are scratch,
        /// <paramref name="joins"/> gets the join records (JoinStride per end). Shared by the game (PanoramaWork.SmoothTrails) and the
        /// host (Scene.SmoothTrails), so PB-P1 holds.</summary>
        public static void SmoothAll<TPt, TTr, TF>(ref TPt pts, ref TTr trails, ref TF a, ref TF b, ref TF joins)
            where TPt : struct, IItems<float2>
            where TTr : struct, IItems<PanoTrail>
            where TF : struct, IFloats
        {
            int nt = trails.Count;
            joins.Resize(nt * 2 * JoinStride);
            // 1. joins on the true routes
            for (int t = 0; t < nt; t++)
                for (int e = 0; e < 2; e++)
                {
                    int o = (2 * t + e) * JoinStride;
                    for (int k = 0; k < JoinStride; k++)
                        joins.Set(o + k, 0f);
                    joins.Set(o, -1f);
                    PanoTrail tr = trails.Get(t);
                    if (tr.Loop != 0 || tr.Count < 2)
                        continue;
                    float2 p = pts.Get(tr.First + (e == 0 ? 0 : tr.Count - 1));
                    float best = JoinTolM;
                    int target = -1;
                    for (int u = 0; u < nt; u++)
                    {
                        PanoTrail tu = trails.Get(u);
                        if (u == t || tu.Loop != 0 || tu.Count < 2)
                            continue;
                        if (math.distance(p, pts.Get(tu.First)) <= JoinTolM || math.distance(p, pts.Get(tu.First + tu.Count - 1)) <= JoinTolM)
                            continue;
                        float d = DistToLine(ref pts, tu.First, tu.Count, p);
                        if (d < best)
                        {
                            best = d;
                            target = u;
                        }
                    }
                    joins.Set(o, target);
                }
            // 1b. a join near an end of the joined trail that bends itself is dropped: that end's bend would move the line the join lands
            // on (a chain of joins, two trails joining each other). Near: the joined point within its tolerance and keep plus the bend.
            float nearEnd = JoinBendM + JoinTolM + SmoothKeepM(1e6f, false);
            for (int t = 0; t < nt; t++)
                for (int e = 0; e < 2; e++)
                {
                    int o = (2 * t + e) * JoinStride, u = (int)joins.Get(o);
                    if (u < 0)
                        continue;
                    PanoTrail tr = trails.Get(t), tu = trails.Get(u);
                    float2 p = pts.Get(tr.First + (e == 0 ? 0 : tr.Count - 1));
                    float ju0 = joins.Get(2 * u * JoinStride), ju1 = joins.Get((2 * u + 1) * JoinStride);
                    bool near0 = math.distance(p, pts.Get(tu.First)) <= nearEnd && (ju0 >= 0f || ju0 < -1.5f);
                    bool near1 = math.distance(p, pts.Get(tu.First + tu.Count - 1)) <= nearEnd && (ju1 >= 0f || ju1 < -1.5f);
                    if (near0 || near1)
                        joins.Set(o, -2f);   // -2: dropped here; it still counts as a joined end for the later checks (order-free)
                }
            for (int i = 0; i < 2 * nt; i++)
                if (joins.Get(i * JoinStride) < -1.5f)
                    joins.Set(i * JoinStride, -1f);
            // 2. smooth
            for (int t = 0; t < nt; t++)
            {
                PanoTrail tr = trails.Get(t);
                tr.First = SmoothSpine(ref pts, tr.First, tr.Count, tr.Loop != 0, tr.WidthM, ref a, ref b, out tr.Count);
                trails.Set(t, tr);
            }
            // 3. the joined points and tangents on the smooth lines (all before any bend)
            for (int t = 0; t < nt; t++)
                for (int e = 0; e < 2; e++)
                {
                    int o = (2 * t + e) * JoinStride, u = (int)joins.Get(o);
                    if (u < 0)
                        continue;
                    PanoTrail tr = trails.Get(t), tu = trails.Get(u);
                    float2 p = pts.Get(tr.First + (e == 0 ? 0 : tr.Count - 1));
                    float2 q = NearestOnLine(ref pts, tu.First, tu.Count, p, out float2 dir);
                    joins.Set(o + 1, q.x);
                    joins.Set(o + 2, q.y);
                    joins.Set(o + 3, dir.x);
                    joins.Set(o + 4, dir.y);
                }
            // 4. bend
            for (int t = 0; t < nt; t++)
            {
                int o0 = 2 * t * JoinStride, o1 = (2 * t + 1) * JoinStride;
                bool j0 = joins.Get(o0) >= 0f, j1 = joins.Get(o1) >= 0f;
                if (!j0 && !j1)
                    continue;
                PanoTrail tr = trails.Get(t);
                float len = LineLength(ref pts, tr.First, tr.Count);
                if (!(len >= JoinMinLenM))
                {
                    joins.Set(o0, -1f);
                    joins.Set(o1, -1f);
                    continue;
                }
                float lb = math.min(JoinBendM, JoinBendShare * len);
                float2 e0 = new float2(joins.Get(o0 + 1), joins.Get(o0 + 2)), d0 = new float2(joins.Get(o0 + 3), joins.Get(o0 + 4));
                float2 e1 = new float2(joins.Get(o1 + 1), joins.Get(o1 + 2)), d1 = new float2(joins.Get(o1 + 3), joins.Get(o1 + 4));
                // the trail's own direction near each end (leaving at the start, arriving at the end); the tangent turns to agree
                float2 out0 = math.normalizesafe(ArcPoint(ref pts, tr.First, tr.Count, math.min(5f, 0.5f * len), out _) - pts.Get(tr.First));
                float2 in1 = math.normalizesafe(pts.Get(tr.First + tr.Count - 1) - ArcPoint(ref pts, tr.First, tr.Count, len - math.min(5f, 0.5f * len), out _));
                if (math.dot(d0, out0) < 0f)
                    d0 = -d0;
                if (math.dot(d1, in1) < 0f)
                    d1 = -d1;
                float cosMax = math.cos(math.radians(JoinMaxDeg));
                if (j0 && math.dot(d0, out0) < cosMax)
                {
                    j0 = false;
                    joins.Set(o0, -1f);
                }
                if (j1 && math.dot(d1, in1) < cosMax)
                {
                    j1 = false;
                    joins.Set(o1, -1f);
                }
                int nf = pts.Count, f = tr.First, n = tr.Count, nb = math.max(3, (int)math.ceil(lb / JoinStepM));
                float2 p1 = ArcPoint(ref pts, f, n, lb, out float2 t1), p0 = ArcPoint(ref pts, f, n, len - lb, out float2 t0);
                // the bend's chord must run with both tangents and not be much longer than the bend: else the curve kinks or loops (a
                // short trail whose end moved far sideways); the corner stays
                float2 c0 = math.normalizesafe(p1 - e0), c1 = math.normalizesafe(e1 - p0);
                if (j0 && (math.dot(c0, d0) < cosMax || math.dot(c0, t1) < cosMax || math.distance(e0, p1) > 1.5f * lb))
                {
                    j0 = false;
                    joins.Set(o0, -1f);
                }
                if (j1 && (math.dot(c1, d1) < cosMax || math.dot(c1, t0) < cosMax || math.distance(p0, e1) > 1.5f * lb))
                {
                    j1 = false;
                    joins.Set(o1, -1f);
                }
                if (!j0 && !j1)
                    continue;
                float cut0 = j0 ? lb : -1f, cut1 = j1 ? len - lb : len + 1f;
                if (j0)
                {
                    float dd = math.distance(e0, p1);
                    for (int k = 0; k < nb; k++)
                        AddPt(ref pts, nf, Hermite(e0, d0 * dd, p1, t1 * dd, k / (float)nb));
                    AddPt(ref pts, nf, p1);
                }
                float s = 0f;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0)
                        s += math.distance(pts.Get(f + i - 1), pts.Get(f + i));
                    if (s > cut0 && s < cut1)
                        AddPt(ref pts, nf, pts.Get(f + i));
                }
                if (j1)
                {
                    float dd = math.distance(p0, e1);
                    AddPt(ref pts, nf, p0);
                    for (int k = 1; k <= nb; k++)
                        AddPt(ref pts, nf, Hermite(p0, t0 * dd, e1, d1 * dd, k / (float)nb));
                }
                if (pts.Count - nf >= 2)
                {
                    tr.First = nf;
                    tr.Count = pts.Count - nf;
                    trails.Set(t, tr);
                }
            }
        }

        /// <summary>Appends <paramref name="p"/> unless it repeats the last point of the line that starts at <paramref name="first"/>.</summary>
        private static void AddPt<TPt>(ref TPt pts, int first, float2 p) where TPt : struct, IItems<float2>
        {
            if (pts.Count > first && math.distancesq(pts.Get(pts.Count - 1), p) < 1e-6f)
                return;
            pts.Add(p);
        }

        /// <summary>The cubic Hermite curve from p0 (tangent m0) to p1 (tangent m1) at u in 0..1.</summary>
        public static float2 Hermite(float2 p0, float2 m0, float2 p1, float2 m1, float u)
        {
            float u2 = u * u, u3 = u2 * u;
            return (2f * u3 - 3f * u2 + 1f) * p0 + (u3 - 2f * u2 + u) * m0 + (-2f * u3 + 3f * u2) * p1 + (u3 - u2) * m1;
        }

        private static float LineLength<TPt>(ref TPt pts, int f, int n) where TPt : struct, IItems<float2>
        {
            float len = 0f;
            for (int i = 0; i + 1 < n; i++)
                len += math.distance(pts.Get(f + i), pts.Get(f + i + 1));
            return len;
        }

        private static float DistToLine<TPt>(ref TPt pts, int f, int n, float2 p) where TPt : struct, IItems<float2>
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < n; i++)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, pts.Get(f + i), pts.Get(f + i + 1)));
            return best;
        }

        /// <summary>The nearest point to <paramref name="p"/> on the open line pts[f .. f + n) and that segment's direction.</summary>
        private static float2 NearestOnLine<TPt>(ref TPt pts, int f, int n, float2 p, out float2 dir) where TPt : struct, IItems<float2>
        {
            float best = float.MaxValue;
            float2 q = pts.Get(f);
            dir = new float2(1f, 0f);
            for (int i = 0; i + 1 < n; i++)
            {
                float2 a = pts.Get(f + i), b = pts.Get(f + i + 1), ab = b - a;
                float t = math.saturate(math.dot(p - a, ab) / math.max(math.lengthsq(ab), 1e-6f));
                float2 c = a + ab * t;
                float d = math.distancesq(p, c);
                if (d < best && math.lengthsq(ab) > 1e-8f)
                {
                    best = d;
                    q = c;
                    dir = math.normalize(ab);
                }
            }
            return q;
        }

        /// <summary>The point at arc <paramref name="s"/> (m) along the open line pts[f .. f + n) and its segment's direction.</summary>
        private static float2 ArcPoint<TPt>(ref TPt pts, int f, int n, float s, out float2 dir) where TPt : struct, IItems<float2>
        {
            dir = new float2(1f, 0f);
            float at = 0f;
            for (int i = 0; i + 1 < n; i++)
            {
                float2 a = pts.Get(f + i), b = pts.Get(f + i + 1);
                float len = math.distance(a, b);
                if (len < 1e-6f)
                    continue;
                dir = (b - a) / len;
                if (at + len >= s || i + 2 == n)
                    return math.lerp(a, b, math.saturate((s - at) / len));
                at += len;
            }
            return pts.Get(f + n - 1);
        }

        // ---- inked lines at map scale ---------------------------------------------------------------------------------------------

        /// <summary>A screen line (trail, road) is resampled every InkStepKl x kl px and smoothed to a Gaussian of InkSigmaKl x kl px
        /// (kl = (1 + width / 1024) / 2, the line width scale: 6 px on the 4096 px poster). The plan smoothing cannot know the picture's
        /// scale, and the drape on the 4 m height grid adds its own short wobble. At most InkMaxPts points per line.
        /// InkSigmaMinPx: the Gaussian never goes under 4 px. With 2.4 px, the hub's 1024 px panel kept bends of 6 to 10 px, and the
        /// panel is shown at 520 px at 1080p (PB-line on the panel).</summary>
        public const float InkSigmaKl = 2.4f, InkStepKl = 0.8f, InkSigmaMinPx = 4f;
        public const int InkMaxPts = 16384;

        /// <summary>The inked line's Gaussian (px) for a picture of line scale <paramref name="kl"/>.</summary>
        public static float InkSigmaPx(float kl) => math.max(InkSigmaKl * kl, InkSigmaMinPx);

        /// <summary>A trail's ink width (px): TrailInkPx x kl, at least TrailInkMinPx. The 1024 px panel shown at 520 px halves the
        /// line, and the texture has no mip chain: a 1.6 px line read as a faint broken thread at 1080p.</summary>
        public const float TrailInkPx = 1.6f, TrailInkMinPx = 2.4f;
        public static float TrailWidthPx(float kl) => math.max(TrailInkPx * kl, TrailInkMinPx);
        /// <summary>Trail ink: the casing's alpha on open snow and in forest (a cut through forest shows a quieter casing), the
        /// forest share from the cover (smoothstep TrailForestFrom .. TrailForestTo), the ink alpha, the dash (px x kl) of black trails.</summary>
        public const float TrailHaloAlpha = 0.55f, TrailHaloForestAlpha = 0.4f, TrailForestFrom = 0.2f, TrailForestTo = 0.4f, TrailInkAlpha = 0.85f;
        public const float TrailDashOnKl = 6f, TrailDashPeriodKl = 10f;
        public static readonly float3 TrailHalo = new float3(250f, 251f, 253f);

        /// <summary>The trail inks (BakeLines passes 1..InkCount): InkGreen, InkBlue, InkBlack (the North American three), then the European
        /// grading's own InkRed and InkRoute. Black and route lines are dashed (InkDashed).</summary>
        public const int InkGreen = 1, InkBlue = 2, InkBlack = 3, InkRed = 4, InkRoute = 5, InkCount = 5;

        /// <summary>A trail's ink color: 1 green, 2 blue, 4 red, 5 route orange, else black. Each is the label mark's class color
        /// (PosterRules.MarkColor) a little deeper, so a thin line on snow reads the same class as its mark.</summary>
        public static float3 TrailInk(int ink) => ink == InkGreen ? new float3(31f, 154f, 76f) : ink == InkBlue ? new float3(31f, 95f, 200f)
            : ink == InkRed ? new float3(200f, 38f, 34f) : ink == InkRoute ? new float3(232f, 118f, 14f) : new float3(14f, 14f, 18f);

        /// <summary>The North American ink of a rating band (BakeLines passes 1 green, 2 blue, 3 black; TrailInk(InkClass(band)) is its
        /// color). A trail record without an ink (PanoTrail.Ink 0: a host scene) paints this.</summary>
        public static int InkClass(int band) => band == 1 ? InkGreen : band == 2 ? InkBlue : InkBlack;

        /// <summary>The ink of a trail in the grading scheme in use, from the SAME inputs as its label mark (the hub's
        /// TrailMarkAndInk: PosterRules.MarkShape / MarkColor(band, euClass, eu) with euClass = DisplayUnits.EuClassOf(band, crux grade)).
        /// North American by band (InkClass). European by class: 1 green, 2 blue, 3 red, 4 black, 5 the ski route; Flat or unknown black.
        /// PanoramaBatch PB-ink checks every band x class x scheme against MarkColor and the painted lines of a scene in both schemes.</summary>
        public static int TrailInkOf(int band, int euClass, bool eu)
        {
            if (!eu)
                return InkClass(band);
            switch (euClass)
            {
                case 1: return InkGreen;
                case 2: return InkBlue;
                case 3: return InkRed;
                case 5: return InkRoute;
                default: return InkBlack;
            }
        }

        /// <summary>The ink a trail record paints: its own (the hub's scheme-aware TrailInkOf), else its band's North American ink.</summary>
        public static int InkOf(in PanoTrail t) => t.Ink > 0 ? t.Ink : InkClass(t.Band);

        /// <summary>Black and the ski route are dashed lines (black: apart from the lift lines; route: an unpatrolled route on a European map).</summary>
        public static bool InkDashed(int ink) => ink == InkBlack || ink == InkRoute;

        /// <summary>Water coverage (PanoField.WaterCoverAt) above which no filler tree or frame group is placed, and above which no
        /// tree or building is drawn (the game's trees and buildings stand on land; a shore object keeps its place).</summary>
        public const float WaterNoFillerCover = 0.02f, WaterNoObjectCover = 0.5f;

        /// <summary>Appends to <paramref name="dst"/> the inked line of the raw screen samples src[at + InkStride * i], i in 0 .. n
        /// (PanoramaRules.InkStride, in order along the line): resampled every <paramref name="stepPx"/> of screen arc, then smoothed by
        /// [1 2 1] / 4 passes to a Gaussian of <paramref name="sigmaPx"/>, both ends kept. A resampled point is hidden (k -1) when either
        /// raw sample of its stretch is hidden; k and the width interpolate. A point beside a hidden one is not smoothed. A line under three
        /// steps long (or not finite) is copied. Returns the count.</summary>
        public static int InkLine<TS, TD>(ref TS src, int at, int n, ref TD dst, float stepPx, float sigmaPx)
            where TS : struct, TrailMapRules.IFloatGrid
            where TD : struct, IFloats
        {
            const int S = PanoramaRules.InkStride;
            if (n <= 0)
                return 0;
            float len = 0f;
            for (int i = 0; i + 1 < n; i++)
                len += math.distance(new float2(src.Get(at + i * S), src.Get(at + i * S + 1)), new float2(src.Get(at + (i + 1) * S), src.Get(at + (i + 1) * S + 1)));
            if (n < 2 || !(len > 3f * stepPx) || !(len < 1e7f))
            {
                for (int i = 0; i < n * S; i++)
                    dst.Add(src.Get(at + i));
                return n;
            }
            int m = math.min((int)math.ceil(len / stepPx) + 1, InkMaxPts);
            float step = len / (m - 1);
            int start = dst.Count, seg = 0;
            float segStart = 0f;
            float segLen = math.distance(new float2(src.Get(at), src.Get(at + 1)), new float2(src.Get(at + S), src.Get(at + S + 1)));
            for (int k = 0; k < m; k++)
            {
                float s = k * step;
                while (segStart + segLen < s && seg < n - 2)
                {
                    segStart += segLen;
                    seg++;
                    segLen = math.distance(new float2(src.Get(at + seg * S), src.Get(at + seg * S + 1)), new float2(src.Get(at + (seg + 1) * S), src.Get(at + (seg + 1) * S + 1)));
                }
                if (k == m - 1)
                    seg = n - 2;   // the last point is the raw last point
                float u = k == m - 1 ? 1f : segLen > 1e-6f ? math.saturate((s - segStart) / segLen) : 0f;
                int oa = at + seg * S, ob = oa + S;
                float ka = src.Get(oa + 2), kb = src.Get(ob + 2);
                dst.Add(math.lerp(src.Get(oa), src.Get(ob), u));
                dst.Add(math.lerp(src.Get(oa + 1), src.Get(ob + 1), u));
                dst.Add(ka < 0f || kb < 0f ? -1f : math.lerp(ka, kb, u));
                dst.Add(math.lerp(src.Get(oa + 3), src.Get(ob + 3), u));
            }
            // a point beside a hidden one stays: each drawn stretch smooths on its own (never pulled toward samples behind a ridge)
            int passes = math.clamp((int)math.round(2f * sigmaPx * sigmaPx / (step * step)), 0, 64);
            for (int pass = 0; pass < passes; pass++)
            {
                float px = dst.Get(start), py = dst.Get(start + 1);
                for (int k = 1; k < m - 1; k++)
                {
                    int o = start + k * S;
                    float cx = dst.Get(o), cy = dst.Get(o + 1);
                    bool hid = dst.Get(o + 2) < 0f;
                    if (hid == dst.Get(o - S + 2) < 0f && hid == dst.Get(o + S + 2) < 0f)
                    {
                        dst.Set(o, 0.25f * px + 0.5f * cx + 0.25f * dst.Get(o + S));
                        dst.Set(o + 1, 0.25f * py + 0.5f * cy + 0.25f * dst.Get(o + S + 1));
                    }
                    px = cx;
                    py = cy;
                }
            }
            return m;
        }

        /// <summary>The road ribbons. <paramref name="line"/> holds the roads' inked lines (InkRoads records: a head
        /// float, the count, then count x InkStride), <paramref name="kinds"/> one PanoramaRoads kind per record in the same order. Three strokes
        /// over all roads, each blended once (no beads where roads meet): the light casings (a small road has none), the warm gray surfaces (a
        /// small road narrower and lighter), the highways' pale center lines. The mask is all zero before and after (InkBlend).</summary>
        public static void StrokeRoads<TC, TM, TL, TK>(ref TC img, ref TM mask, int w, int h, ref TL line, ref TK kinds, float kl)
            where TC : struct, PanoramaRules.IColorBuffer
            where TM : struct, TrailMapRules.IFloatGrid
            where TL : struct, IFloats
            where TK : struct, IFloats
        {
            for (int pass = 0; pass < 3; pass++)
            {
                int4 box = PanoramaRules.InkBoxEmpty;
                int r = 0;
                for (int at = 0; at + 1 < line.Count; at += 2 + PanoramaRules.InkStride * (int)line.Get(at + 1), r++)
                {
                    int kind = r < kinds.Count ? (int)kinds.Get(r) : PanoramaRoads.KindMajor;
                    bool small = kind == PanoramaRoads.KindSmall, highway = kind == PanoramaRoads.KindHighway;
                    if (pass == 0 && small || pass == 2 && !highway)
                        continue;
                    float a = pass == 0 ? RoadCasingAlpha : pass == 2 ? RoadCenterAlpha : small ? RoadSmallAlpha : RoadAlpha;
                    float mul = pass == 2 ? RoadCenterShare : pass == 1 && small ? RoadSmallShare : 1f;
                    PanoramaRules.InkCoverScaled(ref mask, w, h, ref line, at + 2, (int)line.Get(at + 1), 0f, a, mul, pass == 0 ? RoadCasingKl * kl : 0f,
                        0f, 0f, ref box);
                }
                PanoramaRules.InkBlend(ref img, ref mask, w, h, box, pass == 0 ? RoadCasing : pass == 1 ? RoadInk : RoadCenter);
            }
        }

        // ---- painted parking lots -----------------------------------------------------------------------------------------------------

        /// <summary>A lot's paved patch (a pale gray a little darker than the snow, so it reads as paving, not as a trail), its edge line
        /// (RoadInk), the stall ticks (RoadInk) and their alphas. A few schematic ticks: every stall, or every k-th one (k up to LotTickStrideMax),
        /// the first that stands LotTickMinKl x kl px apart on the picture (a stall is about 2 px wide on the Corwen poster); none when even every
        /// LotTickStrideMax-th stall stands closer (the panel shows the patch alone).</summary>
        public static readonly float3 LotPave = new float3(170f, 162f, 150f);
        public const float LotPaveAlpha = 0.95f, LotEdgeAlpha = 0.9f, LotTickAlpha = 0.8f, LotEdgeKl = 0.6f, LotTickKl = 0.45f, LotTickMinKl = 2.2f;
        /// <summary>A painted lot is at least LotMinPxKl x kl px long and LotMinWPxKl x kl px wide on the picture (60 x 38 px
        /// on the 4096 poster: the patch shows around its P badge, 1.4 sides), grown away from its road when the spaces make it smaller.</summary>
        public const float LotMinPxKl = 24f, LotMinWPxKl = 15f;
        /// <summary>The patch is drawn as LotCells x LotCells terrain-following quads (one mask, one blend: no seams).</summary>
        public const int LotCells = 4, LotTickStrideMax = 4;

        /// <summary>The lot grown to LotMinPxKl x LotMinWPxKl (x kl px) on the picture, away from its road (the edge on the
        /// road side stays).</summary>
        public static PanoramaRoads.Lot LotSized<TT, TH>(ref TT ftab, ref TT ctab, ref TH field, in PanoramaRules.View v, PanoramaRoads.Lot lot, float kl)
            where TT : struct, TrailMapRules.IFloatGrid
            where TH : struct, PanoramaRules.IHeightField
        {
            float g = field.Height(lot.C.x, lot.C.y);
            float2 n = new float2(-lot.U.y, lot.U.x);
            float2 c0 = PanoramaRules.Project(ref ftab, ref ctab, v, lot.C.x, lot.C.y, g).xy;
            float2 cu = PanoramaRules.Project(ref ftab, ref ctab, v, lot.C.x + lot.U.x, lot.C.y + lot.U.y, g).xy;
            float2 cn = PanoramaRules.Project(ref ftab, ref ctab, v, lot.C.x + n.x, lot.C.y + n.y, g).xy;
            float pu = math.distance(c0, cu), pn = math.distance(c0, cn);
            float l = pu > 1e-4f ? LotMinPxKl * kl / (2f * pu) : 0f, wd = pn > 1e-4f ? LotMinWPxKl * kl / (2f * pn) : 0f;
            l = math.min(l, lot.HalfL * 4f);
            wd = math.min(wd, lot.HalfW * 4f);
            if (lot.HalfL < l)
                lot.HalfL = l;
            if (lot.HalfW < wd)
            {
                float2 away = lot.HasLink != 0 ? math.normalizesafe(lot.C - lot.Edge) : n;
                lot.C += away * (wd - lot.HalfW);
                lot.HalfW = wd;
            }
            return lot;
        }

        /// <summary>The lot's patch and link into the mask at full alpha, not blended (the tree corridor).</summary>
        public static void LotCover<TM, TT, TH>(ref TM mask, ref TT ftab, ref TT ctab, ref TH field, in PanoramaRules.View v, in PanoramaRoads.Lot lot)
            where TM : struct, TrailMapRules.IFloatGrid
            where TT : struct, TrailMapRules.IFloatGrid
            where TH : struct, PanoramaRules.IHeightField
        {
            int4 box = PanoramaRules.InkBoxEmpty;
            float2 u = lot.U, n = new float2(-lot.U.y, lot.U.x);
            MaskQuad(ref mask, v.Width, v.Height, ref ftab, ref ctab, ref field, v, lot.C - u * lot.HalfL - n * lot.HalfW, lot.C + u * lot.HalfL - n * lot.HalfW,
                lot.C + u * lot.HalfL + n * lot.HalfW, lot.C - u * lot.HalfL + n * lot.HalfW, 1f, ref box);
        }

        /// <summary>One lot (PanoramaRoads.LotBox) into the picture: the patch and its link to the road into the mask, blended once in
        /// LotPave; then the edge line and the stall ticks (along both long sides, LotStallM deep, LotStallPitchM apart).
        /// a lightened road surface with the road's pale casing as its edge and pale ticks. Every point
        /// stands on the terrain (<paramref name="field"/>). <paramref name="fade"/> is the road fade at the lot (PanoramaRoads.FadeK); the caller
        /// skips a lot whose center is hidden. <paramref name="scratch"/> holds one inked edge (5 x InkStride floats).</summary>
        public static void PaintLot<TC, TM, TT, TH, TS>(ref TC img, ref TM mask, ref TT ftab, ref TT ctab, ref TH field, in PanoramaRules.View v,
            in PanoramaRoads.Lot lot, float fade, float kl, ref TS scratch)
            where TC : struct, PanoramaRules.IColorBuffer
            where TM : struct, TrailMapRules.IFloatGrid
            where TT : struct, TrailMapRules.IFloatGrid
            where TH : struct, PanoramaRules.IHeightField
            where TS : struct, IFloats
        {
            if (!(fade > 0.02f))
                return;
            int w = v.Width, h = v.Height;
            float2 u = lot.U, n = new float2(-lot.U.y, lot.U.x);
            int4 box = PanoramaRules.InkBoxEmpty;
            for (int i = 0; i < LotCells; i++)
                for (int j = 0; j < LotCells; j++)
                {
                    float s0 = -1f + 2f * i / LotCells, s1 = -1f + 2f * (i + 1) / LotCells, t0 = -1f + 2f * j / LotCells, t1 = -1f + 2f * (j + 1) / LotCells;
                    MaskQuad(ref mask, w, h, ref ftab, ref ctab, ref field, v,
                        lot.C + u * (lot.HalfL * s0) + n * (lot.HalfW * t0), lot.C + u * (lot.HalfL * s1) + n * (lot.HalfW * t0),
                        lot.C + u * (lot.HalfL * s1) + n * (lot.HalfW * t1), lot.C + u * (lot.HalfL * s0) + n * (lot.HalfW * t1), LotPaveAlpha * fade, ref box);
                }
            if (lot.HasLink != 0)
            {
                float2 d = lot.Join - lot.Edge;
                float len = math.length(d);
                if (len > 0.5f)
                {
                    float2 dn = new float2(-d.y, d.x) / len * (0.5f * PanoramaRoads.LotLinkM);
                    MaskQuad(ref mask, w, h, ref ftab, ref ctab, ref field, v, lot.Edge - dn, lot.Join - dn, lot.Join + dn, lot.Edge + dn, LotPaveAlpha * fade, ref box);
                }
            }
            PanoramaRules.InkBlend(ref img, ref mask, w, h, box, LotPave);
            // the edge: one closed inked line (corners and edge middles on the terrain)
            box = PanoramaRules.InkBoxEmpty;
            scratch.Clear();
            for (int k = 0; k <= 8; k++)
            {
                int c = k % 8;
                float2 q = c < 2 ? new float2(c == 0 ? -1f : 0f, -1f) : c < 4 ? new float2(1f, c == 2 ? -1f : 0f) : c < 6 ? new float2(c == 4 ? 1f : 0f, 1f) : new float2(-1f, c == 6 ? 1f : 0f);
                float2 p = lot.C + u * (lot.HalfL * q.x) + n * (lot.HalfW * q.y);
                float3 s = PanoramaRules.Project(ref ftab, ref ctab, v, p.x, p.y, field.Height(p.x, p.y) + 0.3f);
                scratch.Add(s.x);
                scratch.Add(s.y);
                scratch.Add(1f);
                scratch.Add(LotEdgeKl * kl);
            }
            PanoramaRules.InkCover(ref mask, w, h, ref scratch, 0, 9, 0f, LotEdgeAlpha * fade, 0f, 0f, 0f, ref box);
            // the stall ticks: only where the stalls stand far enough apart on the picture
            float3 a0 = PanoramaRules.Project(ref ftab, ref ctab, v, lot.C.x - u.x * PanoramaRoads.LotStallPitchM * 0.5f, lot.C.y - u.y * PanoramaRoads.LotStallPitchM * 0.5f, field.Height(lot.C.x, lot.C.y));
            float3 a1 = PanoramaRules.Project(ref ftab, ref ctab, v, lot.C.x + u.x * PanoramaRoads.LotStallPitchM * 0.5f, lot.C.y + u.y * PanoramaRoads.LotStallPitchM * 0.5f, field.Height(lot.C.x, lot.C.y));
            float stallPx = math.distance(a0.xy, a1.xy);
            int stride = stallPx > 0f ? (int)math.ceil(LotTickMinKl * kl / stallPx) : 0;
            if (stride > LotTickStrideMax)
                stride = 0;
            if (stride > 0 && lot.HalfW * 2f >= PanoramaRoads.LotStallM * 1.5f)
            {
                float pitch = stride * PanoramaRoads.LotStallPitchM;
                int ticks = math.min(PanoramaRoads.LotTickMax, (int)math.floor(2f * lot.HalfL / pitch) - 1);
                for (int side = -1; side <= 1; side += 2)
                    for (int k = 1; k <= ticks; k++)
                    {
                        float along = -lot.HalfL + k * pitch;
                        float2 pa = lot.C + u * along + n * (side * lot.HalfW), pb = lot.C + u * along + n * (side * (lot.HalfW - PanoramaRoads.LotStallM));
                        float3 sa = PanoramaRules.Project(ref ftab, ref ctab, v, pa.x, pa.y, field.Height(pa.x, pa.y) + 0.3f);
                        float3 sb = PanoramaRules.Project(ref ftab, ref ctab, v, pb.x, pb.y, field.Height(pb.x, pb.y) + 0.3f);
                        scratch.Clear();
                        scratch.Add(sa.x); scratch.Add(sa.y); scratch.Add(1f); scratch.Add(LotTickKl * kl);
                        scratch.Add(sb.x); scratch.Add(sb.y); scratch.Add(1f); scratch.Add(LotTickKl * kl);
                        PanoramaRules.InkCover(ref mask, w, h, ref scratch, 0, 2, 0f, LotTickAlpha * fade, 0f, 0f, 0f, ref box);
                    }
            }
            PanoramaRules.InkBlend(ref img, ref mask, w, h, box, RoadCasing);
        }

        /// <summary>One terrain quad (plan corners in order) into the mask: 4x supersampled coverage x alpha, the max per pixel.</summary>
        private static void MaskQuad<TM, TT, TH>(ref TM mask, int w, int h, ref TT ftab, ref TT ctab, ref TH field, in PanoramaRules.View v,
            float2 a, float2 b, float2 c, float2 d, float alpha, ref int4 box)
            where TM : struct, TrailMapRules.IFloatGrid
            where TT : struct, TrailMapRules.IFloatGrid
            where TH : struct, PanoramaRules.IHeightField
        {
            float2 sa = PanoramaRules.Project(ref ftab, ref ctab, v, a.x, a.y, field.Height(a.x, a.y) + 0.2f).xy;
            float2 sb = PanoramaRules.Project(ref ftab, ref ctab, v, b.x, b.y, field.Height(b.x, b.y) + 0.2f).xy;
            float2 sc = PanoramaRules.Project(ref ftab, ref ctab, v, c.x, c.y, field.Height(c.x, c.y) + 0.2f).xy;
            float2 sd = PanoramaRules.Project(ref ftab, ref ctab, v, d.x, d.y, field.Height(d.x, d.y) + 0.2f).xy;
            float2 lo = math.min(math.min(sa, sb), math.min(sc, sd)), hi = math.max(math.max(sa, sb), math.max(sc, sd));
            int x0 = math.max(0, (int)math.floor(lo.x)), x1 = math.min(w - 1, (int)math.ceil(hi.x));
            int y0 = math.max(0, (int)math.floor(lo.y)), y1 = math.min(h - 1, (int)math.ceil(hi.y));
            if (x0 > x1 || y0 > y1 || (x1 - x0) * (y1 - y0) > w * h / 4)
                return;   // off the picture, or a degenerate projection
            bool touched = false;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int hits = 0;
                    for (int s = 0; s < 4; s++)
                    {
                        float2 p = new float2(x + 0.25f + 0.5f * (s & 1), y + 0.25f + 0.5f * (s >> 1));
                        if (InQuad(p, sa, sb, sc, sd))
                            hits++;
                    }
                    if (hits == 0)
                        continue;
                    float cov = alpha * hits * 0.25f;
                    int i = y * w + x;
                    if (cov > mask.Get(i))
                        mask.Set(i, cov);
                    touched = true;
                }
            if (touched)
                box = new int4(math.min(box.x, x0), math.min(box.y, y0), math.max(box.z, x1), math.max(box.w, y1));
        }

        /// <summary>Is p inside the quad a b c d (either winding; a slightly bent quad as two triangles)?</summary>
        private static bool InQuad(float2 p, float2 a, float2 b, float2 c, float2 d) => InTri(p, a, b, c) || InTri(p, a, c, d);

        private static bool InTri(float2 p, float2 a, float2 b, float2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool neg = d1 < 0f || d2 < 0f || d3 < 0f, pos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(neg && pos);
        }
    }

    // ---- records ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A tree of the scene (Scene.cs TreeRow): plan point, ground height, crown width and height (m), Tree.m_State, broadleaf 0/1,
    /// Fg 1 = a view-only foreground framing tree (ForegroundGroups).</summary>
    public struct PanoTree
    {
        public float X, Z, Y, CrownW, HeightM;
        public int State, Broadleaf, Fg;
    }

    /// <summary>A trail: its points Pts[First .. First + Count), PanoramaRules.Kind*, rating band, closed loop 0/1, mean width (m).</summary>
    public struct PanoTrail
    {
        public int First, Count, Kind, Band, Loop;
        public float WidthM;
        /// <summary>The line's ink in the grading scheme in use (PanoramaPasses.TrailInkOf); 0 = the band's North American ink.</summary>
        public int Ink;
        /// <summary>1 = a trail of another part of the area (PanoramaParts): drawn pale, not framed, not named.</summary>
        public int Pale;
        /// <summary>1 = snow lies on it where the ground beside it is bare (PanoramaState.Bare).</summary>
        public int Snow;
    }

    /// <summary>A lift: base and top (plan), its tower points in Pts (TowerCount -1 = none: synthesized), and the prepared towers
    /// Towers[TwFirst .. TwFirst + TwCount) (Prepare fills them).</summary>
    public struct PanoLift
    {
        public float2 Base, Top;
        public int TowerFirst, TowerCount, TwFirst, TwCount;
        /// <summary>PanoramaParts.LiftWhole / LiftBase / LiftTop / LiftPale.</summary>
        public int Shows;
    }

    /// <summary>A building: footprint center, size w x d and height (m), yaw (degrees, the renderer's convention), lodge 0/1, what is
    /// painted (PanoramaShapes; its size is the painted one).</summary>
    public struct PanoBuilding
    {
        public float X, Z, W, D, H, AngleDeg;
        public int Lodge, Shape;
    }

    /// <summary>A content point (Render.cs ContentPt): framing and visibility. Trail -1 = not a trail spine sample.</summary>
    public struct PanoContent
    {
        public float2 P;
        public float H, LenM;
        public int Trail, Edge;
        /// <summary>The point's weight for the framing (PanoramaFraming.Squeeze), 0 for edges and buildings. A point with a weight and
        /// H 0 lies on a trail or on a bowl's outline.</summary>
        public float W;
    }

    public struct PanoStation
    {
        public float2 P;
        public float AngDeg;
        public int Lift, Top;
    }

    /// <summary>A stroke item: depth, index (>= 0 a tree, -1 - k the building k, then the stations after the last building: any number of
    /// buildings), its screen point.</summary>
    public struct PanoItem
    {
        public float D;
        public int Index;
        public float3 S;
    }

    /// <summary>A regular grid: southwest corner, cell (m), columns and rows.</summary>
    public struct PanoGrid
    {
        public float MinX, MinZ, Cell;
        public int Cols, Rows;
        public float MaxX => MinX + (Cols - 1) * Cell;
        public float MaxZ => MinZ + (Rows - 1) * Cell;
    }

    /// <summary>The scalars every pass shares (one record: a NativeArray of one in the game). Written by the single jobs (Prepare, Frame,
    /// Skyline, Strokes), read by the parallel ones.</summary>
    public struct PanoramaState
    {
        public float AzDeg;
        public int Width, Height;
        public float HLo, HHi;
        public float2 ContentMin, ContentMax;
        public float RMinX, RMinZ, RCell;
        public int RCols, RRows;
        public float CMinX, CMinZ, CCell;
        public int CCells;
        public int TreesSuppressed, FillersAdded;
        public PanoramaRules.View V;
        public float PhiMul, ContentTopShare, DMax, Horizon;
        /// <summary>The area's summit and base as the hub defines them (x, z, meters; w = 1 when there is one). AreaGiven 0 = the
        /// host's own rule (the highest visible ground, the busiest bottom station); 1 = the hub's: the Summit and Base spots sit at these
        /// points with these values, and a missing one draws no spot.</summary>
        public int AreaGiven;
        public float4 AreaSummit, AreaBase;
        /// <summary>The lowest trail point (a quiet height only, set when it lies 100 ft or more below the base) and up to two secondary
        /// peaks (x, z, meters; w = 1 when there is one).</summary>
        public float4 AreaLow, AreaPeakA, AreaPeakB;
        public PanoGrid LMain, LBack;
        public int HasLMain, HasLBack;
        public int Samples, TreesDrawn, TreesSkipped, FgTrees, Items, SynthRidge;
        /// <summary>The base anchor (PanoramaRoads.BaseAnchor; HasBase 0 = no lifts) and the foreground band (1: a kept road within
        /// PanoramaRoads.FrameM of the base).</summary>
        public float2 BaseAt;
        public int HasBase, RoadBand;
        /// <summary>1 once Prepare found content (a trail or a lift): an empty scene paints nothing (the caller falls back to Plan).</summary>
        public int Ok;
        /// <summary>1 = the frame step picks AzDeg first (ScanAzimuth, the host's Renderer.ScanAzimuths: ScanSteps azimuths at
        /// ScanPx); 0 = AzDeg is given (a cached scan, a host test). AzScore: the winner's score.</summary>
        public int AzAuto;
        public float AzScore;
        /// <summary>The area's last view (HasPrev 1), kept by ScanAzimuth while it scores within AzKeepShare of the best.</summary>
        public float PrevAz;
        public int HasPrev;
        /// <summary>The hidden set (Overlay): HiddenShare = the trail length the view hides over the whole trail length,
        /// LowTrails = trails under BackLowShare visible, Back = 1 when the scene has a back side (BackSideOf).</summary>
        public float HiddenShare;
        public int LowTrails, Back;
        /// <summary>The share of the height the content ends at, for a picture whose foot carries the hub's words (0 = BottomShareOf the road band).</summary>
        public float Bottom;
        /// <summary>The share of the height left for the sky above the content (0 = TopShare). With one, the view may lie flatter, so a low hill
        /// and a plain stand under a sky too.</summary>
        public float Sky;
        /// <summary>1 = the flat view of a low hill or a plain (FrameView: Sky asked for and at most FlatReliefM of height).</summary>
        public int Flat;
        /// <summary>PanoramaSummer: how much of the height has no snow (0 = none, a winter picture). With SnowLineM (m, 0 = not given) Prepare
        /// works it out from the height the snow starts at. Fall: the leaves, 0 green, 1 fall colors, 2 bare twigs.</summary>
        public float Bare, SnowLineM, Fall;
        /// <summary>PanoramaFraming.Plain (0) or Fitted (1).</summary>
        public int Framing;
        /// <summary>1 = the picture of one part (PanoramaParts): the ground above and beside the part does not widen the frame.</summary>
        public int Part;
        /// <summary>1 = the lines and names are drawn afterwards (PrintWork): the painting leaves out this picture's own trail and lift lines, and
        /// the overlay's trail and lift points keep their fractions and the parts outside the picture.</summary>
        public int Print;
        /// <summary>The art style of the picture (never default: its colors would be black).</summary>
        public PanoramaStyle Style;
    }

    /// <summary>Heights for the rules (Scene.cs Field): the main grid bilinear, the backdrop outside it, a blend over FadeM at the main
    /// grid's edge.</summary>
    public struct PanoField<TF> : PanoramaRules.IHeightField where TF : struct, PanoramaPasses.IFloats
    {
        public TF M, B;
        public PanoGrid MG, BG;
        public int HasM, HasB;
        public float FadeM;

        private static float Bilin(ref TF a, int cols, int rows, float gx, float gz)
        {
            gx = gx > 0f ? math.min(gx, cols - 1.001f) : 0f;   // a NaN reads the edge, not outside the grid
            gz = gz > 0f ? math.min(gz, rows - 1.001f) : 0f;
            int x0 = (int)gx, z0 = (int)gz;
            float tx = gx - x0, tz = gz - z0;
            int i = z0 * cols + x0;
            float a0 = a.Get(i) + (a.Get(i + 1) - a.Get(i)) * tx;
            float a1 = a.Get(i + cols) + (a.Get(i + cols + 1) - a.Get(i + cols)) * tx;
            return a0 + (a1 - a0) * tz;
        }

        public float Backdrop(float x, float z) => HasB == 0 ? 0f : Bilin(ref B, BG.Cols, BG.Rows, (x - BG.MinX) * (1f / BG.Cell), (z - BG.MinZ) * (1f / BG.Cell));

        public float Height(float x, float z)
        {
            if (HasM == 0)
                return Backdrop(x, z);
            float inv = 1f / MG.Cell;
            float gx = (x - MG.MinX) * inv, gz = (z - MG.MinZ) * inv;
            if (gx < 0f || gz < 0f || gx > MG.Cols - 1 || gz > MG.Rows - 1)
                return HasB == 0 ? Bilin(ref M, MG.Cols, MG.Rows, gx, gz) : Backdrop(x, z);
            float hm = Bilin(ref M, MG.Cols, MG.Rows, gx, gz);
            if (HasB == 0)
                return hm;
            float edge = math.min(math.min(gx, gz), math.min(MG.Cols - 1 - gx, MG.Rows - 1 - gz)) * MG.Cell;
            if (edge >= FadeM)
                return hm;
            return math.lerp(Backdrop(x, z), hm, math.smoothstep(0f, FadeM, edge));
        }

        /// <summary>True inside the main grid (where the tree data and the fine light map live).</summary>
        public bool InMain(float x, float z) => HasM != 0 && x >= MG.MinX && z >= MG.MinZ && x <= MG.MinX + (MG.Cols - 1) * MG.Cell && z <= MG.MinZ + (MG.Rows - 1) * MG.Cell;

        // ---- water (PanoramaRules water section) ------------------------------------------------------------------------------------

        /// <summary>The water codes on the main and the backdrop grid (their geometry; PanoramaRules.WaterCode), and per height-grid row
        /// WaterStatStride stats for the [cost] line (HeightsJob: water cells, open cells, sea cells, speed sum, speed max). HasW 0: no water
        /// data (the grids empty, Water is 0 everywhere).</summary>
        public TF WM, WB, WS;
        public int HasW;
        public const int WaterStatStride = 5;

        private static float2 WaterBilin(ref TF a, int cols, int rows, float gx, float gz)
        {
            gx = gx > 0f ? math.min(gx, cols - 1.001f) : 0f;   // a NaN reads the edge, not outside the grid
            gz = gz > 0f ? math.min(gz, rows - 1.001f) : 0f;
            int x0 = (int)gx, z0 = (int)gz;
            int i = z0 * cols + x0;
            return PanoramaRules.WaterBilin(a.Get(i), a.Get(i + 1), a.Get(i + cols), a.Get(i + cols + 1), gx - x0, gz - z0);
        }

        private float2 WaterBack(float x, float z) => HasB == 0 ? float2.zero : WaterBilin(ref WB, BG.Cols, BG.Rows, (x - BG.MinX) * (1f / BG.Cell), (z - BG.MinZ) * (1f / BG.Cell));

        /// <summary>Water at a plan point: x = depth (m), y = the depth of its open part (PanoramaRules.WaterBilin). The main grid, the
        /// backdrop outside it, the same FadeM blend at the main grid's edge as Height.</summary>
        public float2 Water(float x, float z)
        {
            if (HasW == 0)
                return float2.zero;
            if (HasM == 0)
                return WaterBack(x, z);
            float inv = 1f / MG.Cell;
            float gx = (x - MG.MinX) * inv, gz = (z - MG.MinZ) * inv;
            if (gx < 0f || gz < 0f || gx > MG.Cols - 1 || gz > MG.Rows - 1)
                return HasB == 0 ? WaterBilin(ref WM, MG.Cols, MG.Rows, gx, gz) : WaterBack(x, z);
            float2 wm = WaterBilin(ref WM, MG.Cols, MG.Rows, gx, gz);
            if (HasB == 0)
                return wm;
            float edge = math.min(math.min(gx, gz), math.min(MG.Cols - 1 - gx, MG.Rows - 1 - gz)) * MG.Cell;
            if (edge >= FadeM)
                return wm;
            return math.lerp(WaterBack(x, z), wm, math.smoothstep(0f, FadeM, edge));
        }

        /// <summary>The water coverage 0..1 at a plan point (PanoramaRules.WaterCover of Water: the soft shore).</summary>
        public float WaterCoverAt(float x, float z) => HasW == 0 ? 0f : PanoramaRules.WaterCover(Water(x, z).x);
    }

    /// <summary>Every buffer of one panorama build and the passes over them. The game instantiates it twice (NativeList wrappers for the
    /// single jobs, deferred NativeArray views for the parallel ones), the host once (arrays).</summary>
    public struct PanoramaWork<TF, TC, TTree, TItem, TCont, TTrail, TLift, TBld, TStn, TPt>
        where TF : struct, PanoramaPasses.IFloats
        where TC : struct, PanoramaPasses.IColors
        where TTree : struct, PanoramaPasses.IItems<PanoTree>
        where TItem : struct, PanoramaPasses.IItems<PanoItem>
        where TCont : struct, PanoramaPasses.IItems<PanoContent>
        where TTrail : struct, PanoramaPasses.IItems<PanoTrail>
        where TLift : struct, PanoramaPasses.IItems<PanoLift>
        where TBld : struct, PanoramaPasses.IItems<PanoBuilding>
        where TStn : struct, PanoramaPasses.IItems<PanoStation>
        where TPt : struct, PanoramaPasses.IItems<float2>
    {
        // inputs (the snapshot)
        public PanoField<TF> F;
        public TTree InTrees;
        public TTrail Trails;
        public TPt Pts;
        public TLift Lifts;
        public TBld Buildings;
        // scene preparation
        public TCont Content;
        public TStn Stations;
        public TPt Towers;
        public TTree Trees;
        public TF TrailLenM, TrailBox, RGroomed, RNatural, RBowl, RId, Keep, Cover, Stand, ConShare, RawConifers, Valley, BuildingK;
        public TF BlurA, BlurB, BlurC, BlurD, BlurE, BlurF, Scratch;
        // view
        public TF FTab, CTab, ColSamples;
        public TF Depth, Wx, Wz, Wh, LMain, LBack, Sky, SkyS, LitPx, GPx, CanopyPx, SparsePx;
        public TC Img;
        public TItem Items;
        // baked lines: a screen polyline (x, y, open), the lift geometry (GeoStride per support), its per-lift index, the crossing cuts
        public TF Line, Geo, GeoIdx, Cuts;
        // overlay: lines (kind, index, count, then count x (x, y, flags)), spots (kind, x, y, m, visible), in map units
        public TF OvLines, OvSpots;
        // the hidden set (HiddenSet: back, hidden share, low trails, arrow x, y, trail count, lift count, then each trail's
        // visible share, then each lift's back flag), a few hundred bytes
        public TF OvHidden;
        // the roads near the base; the kept roads (PanoramaRoads records: n, width, kind, name, then n x (x, y, z)) and
        // the snapshot's road name table (RoadAggs: the aggregate entities as index low, index high, version low, version high; the game's
        // main thread names them, PanoramaSystem.RoadNamesOf; no pass reads it)
        public TF RoadPts, RoadAggs;
        // the places (PanoramaPlaces: world records in, PlaceStride; overlay records out, OvStride, one per world record)
        public TF Places, OvPlaces;
        /// <summary>The picture's ground map (GroundMap; empty without PanoramaState.Print): GroundCols x GroundRows cells.</summary>
        public TF OvGround;
        /// <summary>1 while GPx holds the road corridor (Roads sets it, Strokes reads and clears it in the same step).</summary>
        public int RoadKeepOn;

        // ==== scene preparation (Prepared.Build) ============================================================================================

        private void AddContent(PanoContent c, ref float lo, ref float hi, ref float2 cmin, ref float2 cmax)
        {
            Content.Add(c);
            cmin = math.min(cmin, c.P);
            cmax = math.max(cmax, c.P);
            float h = F.Height(c.P.x, c.P.y);
            lo = math.min(lo, h);
            hi = math.max(hi, h);
        }

        /// <summary>Every trail's points smoothed (PanoramaPasses.SmoothSpine, appended to Pts; the trail record points at them).
        /// The game's PrepareJob runs it before Prepare; the host smooths its scene with the same function (Scene.SmoothTrails).
        /// PanoramaPasses.SmoothAll (the junction ends bend into the joined trail). BlurB holds the join records (free until
        /// Prepare2 fills it).</summary>
        public void SmoothTrails()
        {
            PanoramaPasses.SmoothAll(ref Pts, ref Trails, ref Scratch, ref BlurA, ref BlurB);
        }

        /// <summary>Part A (one job): content points, lift stations and towers, the building exaggeration, the height range, the raster
        /// frame and each trail's raster box. Part B (Prepare2) runs after the raster and the tree flags.</summary>
        public void Prepare(ref PanoramaState st)
        {
            Content.Clear();
            Stations.Clear();
            Towers.Clear();
            int nt = Trails.Count;
            TrailLenM.Resize(nt);
            for (int t = 0; t < nt; t++)
                TrailLenM.Set(t, 0f);
            float lo = float.MaxValue, hi = float.MinValue;
            float2 cmin = new float2(float.MaxValue), cmax = new float2(float.MinValue), pmin = cmin, pmax = cmax;
            for (int t = 0; t < nt; t++)
            {
                PanoTrail tr = Trails.Get(t);
                int n = tr.Count;
                if (tr.Pale != 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        pmin = math.min(pmin, Pts.Get(tr.First + i));
                        pmax = math.max(pmax, Pts.Get(tr.First + i));
                    }
                    continue;
                }
                bool loop = tr.Loop != 0;
                int segs = loop ? n : n - 1;
                float whole = 0f;
                for (int i = 0; i < segs; i++)
                    whole += math.distance(Pts.Get(tr.First + i), Pts.Get(tr.First + (i + 1) % n));
                float perM = whole > 0f ? PanoramaFraming.TrailWeight(whole, loop) / whole : 0f;
                for (int i = 0; i < segs; i++)
                {
                    float2 a = Pts.Get(tr.First + i), b = Pts.Get(tr.First + (i + 1) % n);
                    float len = math.distance(a, b);
                    int k = math.max(1, (int)math.ceil(len / 5f));
                    float2 dir = math.normalizesafe(b - a), side = new float2(-dir.y, dir.x) * math.max(tr.WidthM, 8f) * 0.5f;
                    for (int j = 0; j < k; j++)
                    {
                        float2 q = math.lerp(a, b, (j + 0.5f) / k);
                        AddContent(new PanoContent { P = q, Trail = loop ? -1 : t, LenM = loop ? 0f : len / k, W = perM * len / k }, ref lo, ref hi, ref cmin, ref cmax);
                        if (!loop)
                        {
                            TrailLenM.Set(t, TrailLenM.Get(t) + len / k);
                            AddContent(new PanoContent { P = q + side, Trail = -1, Edge = 1 }, ref lo, ref hi, ref cmin, ref cmax);
                            AddContent(new PanoContent { P = q - side, Trail = -1, Edge = 1 }, ref lo, ref hi, ref cmin, ref cmax);
                        }
                    }
                }
            }
            for (int l = 0; l < Lifts.Count; l++)
            {
                PanoLift lift = Lifts.Get(l);
                float2 dir = math.normalizesafe(lift.Top - lift.Base);
                float ang = math.degrees(math.atan2(-dir.y, dir.x));
                Stations.Add(new PanoStation { P = lift.Base - dir * PanoramaPasses.StationOffsetM, AngDeg = ang, Lift = l, Top = 0 });
                Stations.Add(new PanoStation { P = lift.Top + dir * PanoramaPasses.StationOffsetM, AngDeg = ang, Lift = l, Top = 1 });
                if (PanoramaParts.BaseShown(lift.Shows))
                    AddContent(new PanoContent { P = lift.Base - dir * PanoramaPasses.StationOffsetM, H = 14f, Trail = -1, W = PanoramaFraming.StationWeight }, ref lo, ref hi, ref cmin, ref cmax);
                if (PanoramaParts.TopShown(lift.Shows))
                    AddContent(new PanoContent { P = lift.Top + dir * PanoramaPasses.StationOffsetM, H = 14f, Trail = -1, W = PanoramaFraming.StationWeight }, ref lo, ref hi, ref cmin, ref cmax);
                float len = math.distance(lift.Base, lift.Top);
                lift.TwFirst = Towers.Count;
                if (lift.TowerCount < 0)
                {
                    int ntw = math.max(1, (int)math.round(len / 115f));
                    for (int i = 0; i <= ntw; i++)
                        Towers.Add(math.lerp(lift.Base + dir * 14f, lift.Top - dir * 14f, i / (float)ntw));
                }
                else
                    for (int i = 0; i < lift.TowerCount; i++)
                        Towers.Add(Pts.Get(lift.TowerFirst + i));
                lift.TwCount = Towers.Count - lift.TwFirst;
                Lifts.Set(l, lift);
            }
            ComputeBuildingK();
            for (int bi = 0; bi < Buildings.Count; bi++)
            {
                PanoBuilding b = Buildings.Get(bi);
                if (b.Shape != PanoramaShapes.House)
                    continue;   // a landmark beside the trails does not move the frame
                float2 bp = new float2(b.X, b.Z);
                bool near = false;
                for (int l = 0; l < Lifts.Count; l++)
                    near |= NearLift(Lifts.Get(l), bp);
                for (int t = 0; t < nt; t++)
                {
                    PanoTrail tr = Trails.Get(t);
                    for (int i = 0; !near && tr.Pale == 0 && i < tr.Count - (tr.Loop != 0 ? 0 : 1); i++)
                        near = TrailMapRules.DistanceToSegment(bp, Pts.Get(tr.First + i), Pts.Get(tr.First + (i + 1) % tr.Count)) < PanoramaPasses.ContentNearM + tr.WidthM * 0.5f;
                }
                if (!near)
                    continue;
                float kx = BuildingK.Get(bi);
                float a = math.radians(b.AngleDeg);
                float2 ax = new float2(math.cos(a), -math.sin(a)) * (b.W * kx * 0.5f), az = new float2(math.sin(a), math.cos(a)) * (b.D * kx * 0.5f);
                float hp = b.H * kx * PanoramaRules.HeightShareOfScale + math.min(b.W, b.D) * kx * 0.42f;
                AddContent(new PanoContent { P = bp - ax - az, H = hp, Trail = -1 }, ref lo, ref hi, ref cmin, ref cmax);
                AddContent(new PanoContent { P = bp + ax - az, H = hp, Trail = -1 }, ref lo, ref hi, ref cmin, ref cmax);
                AddContent(new PanoContent { P = bp + ax + az, H = hp, Trail = -1 }, ref lo, ref hi, ref cmin, ref cmax);
                AddContent(new PanoContent { P = bp - ax + az, H = hp, Trail = -1 }, ref lo, ref hi, ref cmin, ref cmax);
            }
            st.Ok = Content.Count > 0 ? 1 : 0;
            if (st.Ok == 0)
                return;
            st.HLo = lo;
            st.HHi = math.max(hi, lo + 100f);
            if (st.SnowLineM != 0f)
                st.Bare = math.clamp((st.SnowLineM - st.HLo) / (st.HHi - st.HLo), 0.03f, 0.97f);
            st.ContentMin = cmin;
            st.ContentMax = cmax;
            // the raster frame (BuildRaster's first lines) and each trail's cell box; the pale trails are cut and groomed too
            cmin = math.min(cmin, pmin);
            cmax = math.max(cmax, pmax);
            float pad = PanoramaPasses.RasterPadM;
            st.RCell = math.max(PanoramaPasses.RasterCellM, (math.max(cmax.x - cmin.x, cmax.y - cmin.y) + 2f * pad) / PanoramaPasses.RasterMaxCells);
            st.RMinX = cmin.x - pad;
            st.RMinZ = cmin.y - pad;
            st.RCols = (int)math.ceil((cmax.x - cmin.x + 2f * pad) / st.RCell) + 1;
            st.RRows = (int)math.ceil((cmax.y - cmin.y + 2f * pad) / st.RCell) + 1;
            int cells = st.RCols * st.RRows;
            RGroomed.Resize(cells);
            RNatural.Resize(cells);
            RBowl.Resize(cells);
            RId.Resize(cells);
            TrailBox.Resize(nt * 4);
            float soft = PanoramaRules.SwathFeatherM;
            for (int t = 0; t < nt; t++)
            {
                PanoTrail tr = Trails.Get(t);
                float2 bmin = new float2(float.MaxValue), bmax = new float2(float.MinValue);
                for (int k = 0; k < tr.Count; k++)
                {
                    float2 q = Pts.Get(tr.First + k);
                    bmin = math.min(bmin, q);
                    bmax = math.max(bmax, q);
                }
                float half = tr.Loop != 0 ? 0f : math.max(tr.WidthM, 8f) * 0.5f;
                bmin -= half + soft * 2f + PanoramaRules.SwathEndFadeM;
                bmax += half + soft * 2f + PanoramaRules.SwathEndFadeM;
                TrailBox.Set(t * 4, math.max(0, (int)((bmin.x - st.RMinX) / st.RCell)));
                TrailBox.Set(t * 4 + 1, math.min(st.RCols - 1, (int)((bmax.x - st.RMinX) / st.RCell) + 1));
                TrailBox.Set(t * 4 + 2, math.max(0, (int)((bmin.y - st.RMinZ) / st.RCell)));
                TrailBox.Set(t * 4 + 3, math.min(st.RRows - 1, (int)((bmax.y - st.RMinZ) / st.RCell) + 1));
            }
            Keep.Resize(InTrees.Count);
        }

        /// <summary>One raster row (BuildRaster, per cell over the trails in order: the same max and first-id as the host's per-trail fill).</summary>
        public void RasterRow(ref PanoramaState st, int r)
        {
            if (st.Ok == 0 || r >= st.RRows)
                return;
            float soft = PanoramaRules.SwathFeatherM;
            int nt = Trails.Count;
            for (int c = 0; c < st.RCols; c++)
            {
                int i = r * st.RCols + c;
                float g = 0f, nat = 0f, bowl = 0f, id = -1f;
                float2 p = new float2(st.RMinX + c * st.RCell, st.RMinZ + r * st.RCell);
                for (int t = 0; t < nt; t++)
                {
                    if (c < (int)TrailBox.Get(t * 4) || c > (int)TrailBox.Get(t * 4 + 1) || r < (int)TrailBox.Get(t * 4 + 2) || r > (int)TrailBox.Get(t * 4 + 3))
                        continue;
                    PanoTrail tr = Trails.Get(t);
                    float half = tr.Loop != 0 ? 0f : math.max(tr.WidthM, 8f) * 0.5f;
                    float strength = tr.Kind == PanoramaRules.SwathGlade ? 0.6f : 1f;
                    float cov;
                    if (tr.Loop != 0)
                    {
                        float d = Dist(p, tr.First, tr.Count, true);
                        bool inside = InPolygon(p, tr.First, tr.Count);
                        cov = math.saturate((inside ? d : -d) / soft + 0.5f);
                    }
                    else
                    {
                        float wob = (PanoramaRules.Noise(p.x / 70f, p.y / 70f, 31u) - 0.5f) * 2f * PanoramaRules.SwathWidthVar * half
                                  + (PanoramaRules.Noise(p.x / 9f, p.y / 9f, 37u) - 0.5f) * PanoramaRules.SwathRaggedM;
                        float d = DistEnds(p, tr.First, tr.Count, out float beyond);
                        cov = math.saturate((half + wob - d) / soft + 0.5f) * math.saturate(1f - beyond / PanoramaRules.SwathEndFadeM);
                    }
                    cov *= strength;
                    if (tr.Kind == PanoramaRules.SwathBowl)
                    {
                        if (cov > bowl)
                            bowl = cov;
                    }
                    else if (tr.Kind == PanoramaRules.SwathNatural || tr.Kind == PanoramaRules.SwathGlade)
                    {
                        if (cov > nat)
                            nat = cov;
                    }
                    else if (cov > g)
                        g = cov;
                    if (cov > 0.5f && id < 0f)
                        id = t;
                }
                RGroomed.Set(i, g);
                RNatural.Set(i, nat);
                RBowl.Set(i, bowl);
                RId.Set(i, id);
            }
        }

        public float Dist(float2 p, int first, int n, bool loop)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < n; i++)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, Pts.Get(first + i), Pts.Get(first + i + 1)));
            if (loop && n > 2)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, Pts.Get(first + n - 1), Pts.Get(first)));
            return best;
        }

        /// <summary>Distance to an open polyline with square ends (Prepared.DistEnds).</summary>
        public float DistEnds(float2 p, int first, int n, out float beyond)
        {
            float best = float.MaxValue;
            int bi = 0;
            for (int i = 0; i + 1 < n; i++)
            {
                float d = TrailMapRules.DistanceToSegment(p, Pts.Get(first + i), Pts.Get(first + i + 1));
                if (d < best)
                {
                    best = d;
                    bi = i;
                }
            }
            beyond = 0f;
            if (n < 2)
                return best;
            if (bi == 0)
            {
                float2 a = Pts.Get(first), dir = math.normalizesafe(Pts.Get(first + 1) - Pts.Get(first));
                float t = math.dot(p - a, dir);
                if (t < 0f)
                {
                    beyond = -t;
                    best = math.abs(math.dot(p - a, new float2(-dir.y, dir.x)));
                }
            }
            if (bi == n - 2)
            {
                float2 a = Pts.Get(first + n - 1), dir = math.normalizesafe(Pts.Get(first + n - 1) - Pts.Get(first + n - 2));
                float t = math.dot(p - a, dir);
                if (t > 0f)
                {
                    beyond = t;
                    best = math.abs(math.dot(p - a, new float2(-dir.y, dir.x)));
                }
            }
            return best;
        }

        public bool InPolygon(float2 p, int first, int n)
        {
            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float2 pi = Pts.Get(first + i), pj = Pts.Get(first + j);
                if ((pi.y > p.y) != (pj.y > p.y) && p.x < (pj.x - pi.x) * (p.y - pi.y) / (pj.y - pi.y) + pi.x)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>Raster lookup (nearest cell): groomed, natural, bowl coverage and the trail id.</summary>
        public void TrailAt(in PanoramaState st, float x, float z, out float g, out float n, out float b, out int id)
        {
            int c = (int)math.round((x - st.RMinX) / st.RCell), r = (int)math.round((z - st.RMinZ) / st.RCell);
            if (c < 0 || r < 0 || c >= st.RCols || r >= st.RRows)
            {
                g = n = b = 0f;
                id = -1;
                return;
            }
            int i = r * st.RCols + c;
            g = RGroomed.Get(i);
            n = RNatural.Get(i);
            b = RBowl.Get(i);
            id = (int)RId.Get(i);
        }

        /// <summary>TrailAt between the cells: a small hill stands so near that the raster's cells show as saw teeth. snow: the cover by trails that hold snow.</summary>
        private void TrailSoft(in PanoramaState st, float x, float z, out float g, out float n, out float b, out float snow)
        {
            g = n = b = snow = 0f;
            float fx = (x - st.RMinX) / st.RCell, fz = (z - st.RMinZ) / st.RCell;
            int c = (int)math.floor(fx), r = (int)math.floor(fz);
            if (c < 0 || r < 0 || c + 1 >= st.RCols || r + 1 >= st.RRows)
                return;
            for (int k = 0; k < 4; k++)
            {
                int dx = k & 1, dz = k >> 1, i = (r + dz) * st.RCols + c + dx;
                float w = (dx == 0 ? 1f - (fx - c) : fx - c) * (dz == 0 ? 1f - (fz - r) : fz - r);
                g += w * RGroomed.Get(i);
                n += w * RNatural.Get(i);
                b += w * RBowl.Get(i);
                int id = (int)RId.Get(i);
                if (id >= 0 && Trails.Get(id).Snow != 0)
                    snow += w * math.max(RGroomed.Get(i), math.max(RNatural.Get(i), RBowl.Get(i)));
            }
        }

        /// <summary>One input tree's keep flag (SuppressTrees: trees inside a swath drop by the trail kind's keep share, trees on a lift line drop).</summary>
        public void SuppressTree(ref PanoramaState st, int i)
        {
            if (st.Ok == 0 || i >= InTrees.Count)
                return;
            PanoTree t = InTrees.Get(i);
            float2 tp = new float2(t.X, t.Z);
            // The forest thins out before the main grid's edge (no straight wall where the read trees stop)
            if (F.HasM != 0 && !PanoramaRules.TreeEdgeKept(i, PanoramaRules.TreeEdgeKeep(tp, F.MG.MinX, F.MG.MinZ, F.MG.MaxX, F.MG.MaxZ)))
            {
                Keep.Set(i, 0f);
                return;
            }
            float keep = 1f;
            for (int k = 0; k < Trails.Count; k++)
            {
                PanoTrail tr = Trails.Get(k);
                bool inside = tr.Loop != 0
                    ? InPolygon(tp, tr.First, tr.Count) || Dist(tp, tr.First, tr.Count, true) < PanoramaRules.TrailClearPadM
                    : Dist(tp, tr.First, tr.Count, false) < math.max(tr.WidthM, 8f) * 0.5f * PanoramaRules.TrailClearScale + PanoramaRules.TrailClearPadM;
                if (!inside)
                    continue;
                float kk = tr.Kind == PanoramaRules.SwathBowl ? PanoramaRules.KeepBowl : tr.Kind == PanoramaRules.SwathGlade ? PanoramaRules.KeepGlade
                    : tr.Kind == PanoramaRules.SwathNatural ? PanoramaRules.KeepNatural : PanoramaRules.KeepGroomed;
                keep = math.min(keep, kk);
            }
            if (keep < 1f && PanoramaRules.Hash01((uint)i * 2654435761u + 17u) >= keep)
            {
                Keep.Set(i, 0f);
                return;
            }
            bool onLift = false;
            for (int l = 0; l < Lifts.Count; l++)
                onLift |= TrailMapRules.DistanceToSegment(new float2(t.X, t.Z), Lifts.Get(l).Base, Lifts.Get(l).Top) < 6f;
            // a building's painted footprint plus a yard (enlarged tree strokes there cut the walls into tree shapes)
            for (int b = 0; b < Buildings.Count && !onLift; b++)
            {
                PanoBuilding bi = Buildings.Get(b);
                float a = math.radians(bi.AngleDeg), k = BuildingK.Get(b);
                float2 d = new float2(t.X - bi.X, t.Z - bi.Z);
                float lx = math.abs(d.x * math.cos(a) - d.y * math.sin(a)), lz = math.abs(d.x * math.sin(a) + d.y * math.cos(a));
                onLift = lx < bi.W * k * 0.5f + PanoramaPasses.BuildingYardM && lz < bi.D * k * 0.5f + PanoramaPasses.BuildingYardM;
            }
            Keep.Set(i, onLift ? 0f : 1f);
        }

        /// <summary>Part B (one job): the kept trees in input order, the cover grids, the fillers, the valley floor.</summary>
        public void Prepare2(ref PanoramaState st)
        {
            if (st.Ok == 0)
                return;
            Trees.Clear();
            st.TreesSuppressed = 0;
            for (int i = 0; i < InTrees.Count; i++)
            {
                if (Keep.Get(i) > 0.5f)
                    Trees.Add(InTrees.Get(i));
                else
                    st.TreesSuppressed++;
            }
            BuildCover(ref st);
            AddFillers(ref st);
            BuildValley();
        }

        private void Zero(ref TF a, int n)
        {
            a.Resize(n);
            for (int i = 0; i < n; i++)
                a.Set(i, 0f);
        }

        private void BuildCover(ref PanoramaState st)
        {
            PanoGrid m = F.MG;
            float size = math.max(m.MaxX - m.MinX, m.MaxZ - m.MinZ);
            st.CCells = math.min(TrailMapRules.ForestCells, (int)math.ceil(size / TrailMapRules.ForestCellM));
            st.CCell = size / st.CCells;
            st.CMinX = m.MinX;
            st.CMinZ = m.MinZ;
            int n = st.CCells * st.CCells;
            // counts / shares: BlurA / BlurB (broadleaf), BlurC / BlurD (every live tree, the stand), BlurE / BlurF (conifers)
            Zero(ref BlurA, n);
            Zero(ref BlurB, n);
            Zero(ref BlurC, n);
            Zero(ref BlurD, n);
            Zero(ref BlurE, n);
            Zero(ref BlurF, n);
            Zero(ref RawConifers, n);
            for (int i = 0; i < Trees.Count; i++)
            {
                PanoTree t = Trees.Get(i);
                int cell = TrailMapRules.ForestCellOf(t.X, t.Z, new float2(st.CMinX, st.CMinZ), size, st.CCells);
                if (cell >= 0 && t.State != PanoramaRules.DeadState)
                {
                    if (t.Broadleaf != 0)
                        BlurA.Set(cell, BlurA.Get(cell) + 1f);
                    BlurC.Set(cell, BlurC.Get(cell) + 1f);
                    if (t.Broadleaf == 0)
                    {
                        BlurE.Set(cell, BlurE.Get(cell) + 1f);
                        RawConifers.Set(cell, RawConifers.Get(cell) + 1f);
                    }
                }
            }
            for (int pass = 0; pass < PanoramaRules.MassBlurPasses; pass++)
            {
                TrailMapRules.ForestShares(ref BlurA, ref BlurB, st.CCells, st.CCell);
                TrailMapRules.ForestShares(ref BlurE, ref BlurF, st.CCells, st.CCell);
            }
            TrailMapRules.ForestShares(ref BlurC, ref BlurD, st.CCells, st.CCell);
            float perHa = 10000f / (st.CCell * st.CCell);
            Cover.Resize(n);
            Stand.Resize(n);
            ConShare.Resize(n);
            for (int i = 0; i < n; i++)
            {
                float cB = BlurE.Get(i), bB = BlurA.Get(i), all = cB + bB;
                float share = all > 1e-4f ? math.saturate(cB / all) : 0f;
                ConShare.Set(i, share);
                Cover.Set(i, PanoramaRules.MassCover(PanoramaRules.MassDensity(cB, bB, share) * perHa));
                Stand.Set(i, PanoramaRules.StandCover(BlurC.Get(i) * perHa));
            }
        }

        /// <summary>The painted exaggeration per building (ComputeBuildingK): the longest-side cap, then the neighbor cap.</summary>
        private void ComputeBuildingK()
        {
            int n = Buildings.Count;
            BuildingK.Resize(n);
            // k0 in BlurF for the moment (BuildCover zeroes it later)
            BlurF.Resize(n);
            for (int i = 0; i < n; i++)
            {
                PanoBuilding b = Buildings.Get(i);
                BlurF.Set(i, b.Shape != PanoramaShapes.House ? 1f : PanoramaRules.BuildingExaggeration(math.max(b.W, b.D), b.Lodge != 0));
            }
            float stK = PanoramaRules.BuildingExaggeration(17f, false), stArea = 17f * 11f * stK * stK;
            for (int i = 0; i < n; i++)
            {
                PanoBuilding b = Buildings.Get(i);
                float2 bp = new float2(b.X, b.Z);
                Scratch.Clear();
                for (int j = 0; j < n; j++)
                {
                    PanoBuilding o = Buildings.Get(j);
                    if (j != i && o.Shape == PanoramaShapes.House && math.distance(bp, new float2(o.X, o.Z)) < PanoramaRules.NeighborM)
                        Scratch.Add(o.W * o.D * BlurF.Get(j) * BlurF.Get(j));
                }
                for (int s = 0; s < Stations.Count; s++)
                    if (math.distance(bp, Stations.Get(s).P) < PanoramaRules.NeighborM)
                        Scratch.Add(stArea);
                BuildingK.Set(i, BlurF.Get(i));
                if (Scratch.Count == 0)
                    continue;
                SortScratch(Scratch.Count);
                BuildingK.Set(i, PanoramaRules.NeighborCappedK(BlurF.Get(i), b.W * b.D, Scratch.Get(Scratch.Count / 2)));
            }
            // the spacing cap (PanoramaRules.SpacingPair): painted footprints keep a gap, buildings never move. Same loops as the host
            for (int pass = 0; pass < PanoramaRules.SpacingPasses; pass++)
            {
                for (int i = 0; i < n; i++)
                {
                    PanoBuilding a = Buildings.Get(i);
                    for (int j = i + 1; j < n; j++)
                    {
                        PanoBuilding o = Buildings.Get(j);
                        if (math.abs(a.X - o.X) >= PanoramaRules.NeighborM || math.abs(a.Z - o.Z) >= PanoramaRules.NeighborM)
                            continue;
                        float2 kk = PanoramaRules.SpacingPair(new float2(a.X, a.Z), a.W, a.D, a.AngleDeg, BuildingK.Get(i),
                            new float2(o.X, o.Z), o.W, o.D, o.AngleDeg, BuildingK.Get(j), false);
                        BuildingK.Set(i, kk.x);
                        BuildingK.Set(j, kk.y);
                    }
                    for (int s = 0; s < Stations.Count; s++)
                    {
                        PanoStation st = Stations.Get(s);
                        if (math.abs(a.X - st.P.x) >= PanoramaRules.NeighborM || math.abs(a.Z - st.P.y) >= PanoramaRules.NeighborM)
                            continue;
                        float2 kk = PanoramaRules.SpacingPair(new float2(a.X, a.Z), a.W, a.D, a.AngleDeg, BuildingK.Get(i),
                            st.P, 17f, 11f, st.AngDeg, stK, true);
                        BuildingK.Set(i, kk.x);
                    }
                }
            }
        }

        /// <summary>Filler conifers inside the mass (AddFillers): stable hash positions per cover cell, never in a trail or on a lift line.</summary>
        private void AddFillers(ref PanoramaState st)
        {
            st.FillersAdded = 0;
            Scratch.Clear();
            for (int i = 0; i < Trees.Count; i++)
            {
                PanoTree t = Trees.Get(i);
                if (t.Broadleaf == 0 && t.State != PanoramaRules.DeadState)
                    Scratch.Add(t.HeightM);
            }
            if (Scratch.Count == 0)
                return;
            SortScratch(Scratch.Count);
            float hMed = Scratch.Get(Scratch.Count / 2);
            float cellHa = st.CCell * st.CCell / 10000f;
            float maxX = F.MG.MaxX, maxZ = F.MG.MaxZ;
            for (int cz = 0; cz < st.CCells; cz++)
                for (int cx = 0; cx < st.CCells; cx++)
                {
                    int i = cz * st.CCells + cx;
                    float cov = Cover.Get(i);
                    if (cov < PanoramaRules.FillerFromCover)
                        continue;
                    float deficit = st.Style.FillerPerHa * cov * cellHa - RawConifers.Get(i);
                    int n = (int)math.floor(deficit + PanoramaRules.Hash01((uint)i * 977u + 31u));
                    for (int k = 0; k < n; k++)
                    {
                        float x = st.CMinX + (cx + PanoramaRules.Hash01((uint)(i * 8 + k) * 131u + 7u)) * st.CCell;
                        float z = st.CMinZ + (cz + PanoramaRules.Hash01((uint)(i * 8 + k) * 197u + 11u)) * st.CCell;
                        if (x > maxX || z > maxZ)
                            continue;
                        TrailAt(st, x, z, out float g, out float nat, out float bowl, out _);
                        if (g + nat + bowl > 0.02f)
                            continue;
                        if (F.WaterCoverAt(x, z) > PanoramaPasses.WaterNoFillerCover)
                            continue;   // no filler on water (a lake is never painted as land)
                        bool onLift = false;
                        for (int l = 0; l < Lifts.Count; l++)
                            onLift |= TrailMapRules.DistanceToSegment(new float2(x, z), Lifts.Get(l).Base, Lifts.Get(l).Top) < 8f;
                        if (onLift)
                            continue;
                        float hj = hMed * (0.8f + 0.4f * PanoramaRules.Hash01((uint)(i * 8 + k) * 271u + 13u));
                        Trees.Add(new PanoTree { X = x, Z = z, Y = F.Height(x, z), HeightM = hj, CrownW = hj * 0.4f, State = 2, Broadleaf = 0 });
                        st.FillersAdded++;
                    }
                }
        }

        /// <summary>The valley floor under the backdrop: the lowest ground within ValleyRadiusM (a separable min filter).</summary>
        private void BuildValley()
        {
            bool back = F.HasB != 0;
            PanoGrid g = back ? F.BG : F.MG;
            int n = g.Cols, m = g.Rows, rad = math.max(1, (int)(PanoramaPasses.ValleyRadiusM / g.Cell));
            BlurA.Resize(n * m);
            Valley.Resize(n * m);
            for (int r = 0; r < m; r++)
                for (int c = 0; c < n; c++)
                {
                    float lo = float.MaxValue;
                    for (int k = math.max(0, c - rad); k <= math.min(n - 1, c + rad); k++)
                        lo = math.min(lo, back ? F.B.Get(r * n + k) : F.M.Get(r * n + k));
                    BlurA.Set(r * n + c, lo);
                }
            for (int r = 0; r < m; r++)
                for (int c = 0; c < n; c++)
                {
                    float lo = float.MaxValue;
                    for (int k = math.max(0, r - rad); k <= math.min(m - 1, r + rad); k++)
                        lo = math.min(lo, BlurA.Get(k * n + c));
                    Valley.Set(r * n + c, lo);
                }
        }

        public float ValleyAt(float x, float z)
        {
            PanoGrid g = F.HasB != 0 ? F.BG : F.MG;
            int c = math.clamp((int)math.round((x - g.MinX) / g.Cell), 0, g.Cols - 1), r = math.clamp((int)math.round((z - g.MinZ) / g.Cell), 0, g.Rows - 1);
            return Valley.Get(r * g.Cols + c);
        }

        public float CoverAt(in PanoramaState st, float x, float z) => GridAt(ref Cover, st, x, z);

        public float StandAt(in PanoramaState st, float x, float z) => GridAt(ref Stand, st, x, z);

        public float ForestAt(in PanoramaState st, float x, float z) => math.max(CoverAt(st, x, z), StandAt(st, x, z));

        public float ConiferShareAt(in PanoramaState st, float x, float z) => GridAt(ref ConShare, st, x, z);

        private static float GridAt(ref TF g, in PanoramaState st, float x, float z)
        {
            int cells = st.CCells;
            float gx = (x - st.CMinX) / st.CCell - 0.5f, gz = (z - st.CMinZ) / st.CCell - 0.5f;
            if (gx < -0.5f || gz < -0.5f || gx > cells - 0.5f || gz > cells - 0.5f)
                return 0f;
            int x0 = math.clamp((int)math.floor(gx), 0, cells - 1), z0 = math.clamp((int)math.floor(gz), 0, cells - 1);
            int x1 = math.min(x0 + 1, cells - 1), z1 = math.min(z0 + 1, cells - 1);
            float tx = math.saturate(gx - x0), tz = math.saturate(gz - z0);
            float a = math.lerp(g.Get(z0 * cells + x0), g.Get(z0 * cells + x1), tx);
            float b = math.lerp(g.Get(z1 * cells + x0), g.Get(z1 * cells + x1), tx);
            return math.lerp(a, b, tz);
        }

        /// <summary>Heap sort of Scratch[0 .. n) ascending (the host sorts lists of values; equal values are interchangeable).</summary>
        private void SortScratch(int n)
        {
            for (int s = n / 2 - 1; s >= 0; s--)
                SiftScratch(s, n);
            for (int e = n - 1; e > 0; e--)
            {
                float t = Scratch.Get(0);
                Scratch.Set(0, Scratch.Get(e));
                Scratch.Set(e, t);
                SiftScratch(0, e);
            }
        }

        private void SiftScratch(int root, int n)
        {
            while (true)
            {
                int c = 2 * root + 1;
                if (c >= n)
                    return;
                if (c + 1 < n && Scratch.Get(c + 1) > Scratch.Get(c))
                    c++;
                if (Scratch.Get(root) >= Scratch.Get(c))
                    return;
                float t = Scratch.Get(root);
                Scratch.Set(root, Scratch.Get(c));
                Scratch.Set(c, t);
                root = c;
            }
        }

        // ==== framing (Renderer.Frame / FrameAt) ===========================================================================================

        private float DMaxOf(in PanoramaRules.View v)
        {
            PanoGrid g = F.HasB != 0 ? F.BG : F.MG;
            float best = 0f;
            best = math.max(best, PanoramaRules.DepthOf(v, g.MinX, g.MinZ));
            best = math.max(best, PanoramaRules.DepthOf(v, g.MaxX, g.MinZ));
            best = math.max(best, PanoramaRules.DepthOf(v, g.MinX, g.MaxZ));
            best = math.max(best, PanoramaRules.DepthOf(v, g.MaxX, g.MaxZ));
            return best;
        }

        private static float PhiMulOf(int k) => k == 0 ? 0.78f : k == 1 ? 0.88f : k == 2 ? 1f : k == 3 ? 1.12f : k == 4 ? 1.25f : k == 5 ? 0.66f : k == 6 ? 0.54f : k == 7 ? 0.43f : 0.34f;

        /// <summary>The view for st.AzDeg in a st.Width x st.Height frame (Frame): the pitch fitted to the frame's aspect, the screen fit,
        /// the backdrop bend, then the sun's side (SunSide), the light grid frames and the per-pixel buffer sizes.</summary>
        public void Frame(ref PanoramaState st)
        {
            if (st.Ok == 0)
                return;
            FrameView(ref st);
            int w = st.Width, h = st.Height;
            st.V.SunSign = SunSide(st.V);
            st.DMax = st.V.DMin + (st.V.TableCount - 1) * PanoramaRules.TableStepM;
            // light grid frames (LightGrid.Build's first lines)
            st.HasLMain = F.HasM;
            if (F.HasM != 0)
                st.LMain = LightFrame(F.MG, true);
            st.HasLBack = F.HasB;
            if (F.HasB != 0)
                st.LBack = LightFrame(F.BG, false);
            LMain.Resize(st.HasLMain != 0 ? st.LMain.Cols * st.LMain.Rows * PanoramaPasses.LightStride : 0);
            LBack.Resize(st.HasLBack != 0 ? st.LBack.Cols * st.LBack.Rows * PanoramaPasses.LightStride : 0);
            // the per-pixel buffers (every pass writes every element it later reads: the march fills each column's depth, the shade
            // every pixel's color and inputs)
            int px = w * h;
            Depth.Resize(px);
            Wx.Resize(px);
            Wz.Resize(px);
            Wh.Resize(px);
            LitPx.Resize(px);
            GPx.Resize(px);
            CanopyPx.Resize(px);
            SparsePx.Resize(px);
            Img.Resize(px);
            ColSamples.Resize(w);
            Sky.Resize(w);
            SkyS.Resize(w);
        }

        /// <summary>The view's azimuth as the host picks it (Renderer.ScanAzimuths, PR-4), when st.AzAuto is set: for each of
        /// ScanSteps azimuths the view framed at ScanPx x ScanPx (FrameView: the same pitch, fit and bend as the painting's), the columns
        /// marched, then the score (PanoramaRules.AzimuthScore) of the visible trail length (each trail weighted by the square root of its
        /// length), the uphill bonus (the lifts' summed directions, unsnapped) and the hidden lift ends (a station's roof point). The first
        /// highest score wins. Runs in the frame step before Frame (Content, TrailLenM and the stations still held); Frame redoes the
        /// tables and the per-pixel buffers at the painting's size. PB-az: the port's pick equals the host's for every scene.</summary>
        public void ScanAzimuth(ref PanoramaState st)
        {
            if (st.Ok == 0 || st.AzAuto == 0)
                return;
            int w0 = st.Width, h0 = st.Height, n = PanoramaPasses.ScanPx;
            st.Width = n;
            st.Height = n;
            if (st.Framing == PanoramaFraming.Fitted)
            {
                // the picture's own shape: the best view of a wide picture is not always the best view of a square one
                float k = n / (float)math.max(w0, h0);
                st.Width = math.max(16, (int)math.round(w0 * k));
                st.Height = math.max(16, (int)math.round(h0 * k));
            }
            float2 up = float2.zero;
            int shown = 0;
            for (int l = 0; l < Lifts.Count; l++)
                if (Lifts.Get(l).Shows != PanoramaParts.LiftPale)
                {
                    up += math.normalizesafe(Lifts.Get(l).Top - Lifts.Get(l).Base);
                    shown++;
                }
            float agree = math.length(up) / math.max(1, shown);
            float upAz = math.lengthsq(up) < 1e-6f ? 0f : math.degrees(math.atan2(up.x, up.y));
            Depth.Resize(n * n);
            Wx.Resize(n * n);
            Wz.Resize(n * n);
            Wh.Resize(n * n);
            float best = 0f, bestAz = 0f, prevScore = 0f;
            int steps = PanoramaPasses.ScanSteps;
            int prevStep = st.HasPrev != 0 && math.isfinite(st.PrevAz) ? (((int)math.round(st.PrevAz / (360f / steps))) % steps + steps) % steps : -1;
            for (int i = 0; i < steps; i++)
            {
                float az = i * 360f / steps;
                st.AzDeg = az;
                FrameView(ref st);
                float score = ScanScore(st.V, math.cos(math.radians(az - upAz)), agree, st.Framing == PanoramaFraming.Fitted);
                if (i == prevStep)
                    prevScore = score;
                if (i == 0 || score > best)
                {
                    best = score;
                    bestAz = az;
                }
            }
            // The area's last view stays while it scores within AzKeepShare of the best (hysteresis)
            if (prevStep >= 0 && prevScore >= best - math.abs(best) * PanoramaPasses.AzKeepShare)
            {
                best = prevScore;
                bestAz = prevStep * 360f / steps;
            }
            st.AzDeg = bestAz;
            st.AzScore = best;
            st.AzAuto = 0;
            st.Width = w0;
            st.Height = h0;
        }

        /// <summary>The picture cells (PanoramaFraming.Cells) a visible trail crosses in the marched view; a bowl's outline (long, but no line in
        /// the picture) only where the picture holds no other trail.</summary>
        private int Cells(in PanoramaRules.View v)
        {
            bool open = false;
            for (int t = 0; t < TrailLenM.Count; t++)
                open |= TrailLenM.Get(t) > 0f;
            const int n = PanoramaFraming.Cells;
            Scratch.Resize(n * n);
            for (int i = 0; i < n * n; i++)
                Scratch.Set(i, 0f);
            int hit = 0;
            for (int i = 0; i < Content.Count; i++)
            {
                PanoContent c = Content.Get(i);
                if (c.W <= 0f || c.H > 0f || open && c.Trail < 0)
                    continue;
                float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, c.P.x, c.P.y, F.Height(c.P.x, c.P.y) + 0.5f);
                int cell = (int)math.clamp(s.y * n / v.Height, 0f, n - 1f) * n + (int)math.clamp(s.x * n / v.Width, 0f, n - 1f);
                if (Scratch.Get(cell) > 0f || !PointVisible(v, s))
                    continue;
                Scratch.Set(cell, 1f);
                hit++;
            }
            return hit;
        }

        /// <summary>One scan view's score (Renderer.March + Visibility + AzimuthScore, the scan's part only).</summary>
        private float ScanScore(in PanoramaRules.View v, float uphillCos, float agree, bool fitted)
        {
            float dMax = v.DMin + (v.TableCount - 1) * PanoramaRules.TableStepM;
            for (int c = 0; c < v.Width; c++)
                PanoramaRules.MarchColumn(ref F, ref FTab, ref CTab, v, c, dMax, ref Depth, ref Wx, ref Wz, ref Wh);
            int nt = Trails.Count;
            Scratch.Resize(math.max(nt, 1));
            for (int t = 0; t < nt; t++)
                Scratch.Set(t, 0f);
            for (int i = 0; i < Content.Count; i++)
            {
                PanoContent c = Content.Get(i);
                if (c.Trail < 0)
                    continue;
                float g = F.Height(c.P.x, c.P.y);
                float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, c.P.x, c.P.y, g + 0.5f);
                if (PointVisible(v, s))
                    Scratch.Set(c.Trail, Scratch.Get(c.Trail) + c.LenM);
            }
            float weighted = 0f;
            for (int t = 0; t < nt; t++)
            {
                float len = TrailLenM.Get(t);
                if (len > 0f)
                    weighted += math.sqrt(len) * Scratch.Get(t) / len;
            }
            int hidden = 0;
            for (int i = 0; i < Stations.Count; i++)
            {
                PanoStation sn = Stations.Get(i);
                int shows = Lifts.Get(sn.Lift).Shows;
                float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, sn.P.x, sn.P.y, F.Height(sn.P.x, sn.P.y) + 6f);
                if ((sn.Top != 0 ? PanoramaParts.TopShown(shows) : PanoramaParts.BaseShown(shows)) && !PointVisible(v, s))
                    hidden++;
            }
            // a bowl's outline counts as a trail does: a part may hold nothing else
            for (int i = 0; fitted && i < Content.Count; i++)
            {
                PanoContent c = Content.Get(i);
                if (c.Trail < 0 && c.W > 0f && c.H == 0f && PointVisible(v, PanoramaRules.Project(ref FTab, ref CTab, v, c.P.x, c.P.y, F.Height(c.P.x, c.P.y) + 0.5f)))
                    weighted += c.W;
            }
            float score = PanoramaRules.AzimuthScore(weighted, uphillCos, hidden);
            if (!fitted)
                return score;
            float trailM = 0f;
            for (int t = 0; t < nt; t++)
                trailM += TrailLenM.Get(t);
            return PanoramaFraming.ViewScore(score, Cells(v), trailM, uphillCos, agree, v) * PanoramaFraming.WaterWorth(WaterShare(v));
        }

        /// <summary>The share of the marched view that shows water (a coarse sample).</summary>
        private float WaterShare(in PanoramaRules.View v)
        {
            const int n = 48;
            int wet = 0;
            for (int i = 0; F.HasW != 0 && i < n * n; i++)
            {
                int at = (int)((i / n + 0.5f) * v.Height / n) * v.Width + (int)((i % n + 0.5f) * v.Width / n);
                if (!PanoramaRules.IsSky(Depth.Get(at)) && F.WaterCoverAt(Wx.Get(at), Wz.Get(at)) > 0.5f)
                    wet++;
            }
            return wet / (float)(n * n);
        }

        /// <summary>The view only (Frame's first part; the scan's frame): the foreground band, the best of five pitches, the winner's tables.</summary>
        private void FrameView(ref PanoramaState st)
        {
            int w = st.Width, h = st.Height;
            float2 center = (st.ContentMin + st.ContentMax) * 0.5f;
            // the foreground band (a road near the base: the content ends higher, the bottom shows the valley road and the village)
            st.HasBase = PanoramaRoads.BaseAnchor(ref Lifts, ref Buildings, out st.BaseAt) ? 1 : 0;
            st.RoadBand = PanoramaRoads.HasBandRoad(ref RoadPts, st.BaseAt, st.HasBase != 0) ? 1 : 0;
            st.Flat = st.Sky > 0f && st.HHi - st.HLo <= PanoramaPasses.FlatReliefM ? 1 : 0;
            float bandAspect = h * (PanoramaPasses.BottomShareOf(in st) - PanoramaPasses.TopShareOf(in st)) / (w * (1f - 2f * PanoramaPasses.SideShare));
            float bestErr = float.MaxValue;
            int best = 0;
            for (int k = 0; k < (st.Flat != 0 ? 9 : 5); k++)
            {
                float mul = PhiMulOf(k);
                FrameAt(ref st, st.AzDeg, w, h, center, mul, out float aspect);
                float err = math.abs(math.log(aspect / bandAspect)) + 0.25f * math.abs(math.log(mul));
                if (err < bestErr)
                {
                    bestErr = err;
                    best = k;
                }
            }
            // the tables of the winner (FrameAt is deterministic: the same view again)
            FrameAt(ref st, st.AzDeg, w, h, center, PhiMulOf(best), out _);
            st.PhiMul = PhiMulOf(best);
        }

        private static PanoGrid LightFrame(PanoGrid g, bool main)
        {
            float ext = math.max(g.MaxX - g.MinX, g.MaxZ - g.MinZ);
            var lg = new PanoGrid { MinX = g.MinX, MinZ = g.MinZ, Cell = main ? math.max(g.Cell, ext / 640f) : math.max(g.Cell, ext / 320f) };
            lg.Cols = (int)math.ceil((g.MaxX - g.MinX) / lg.Cell) + 1;
            lg.Rows = (int)math.ceil((g.MaxZ - g.MinZ) / lg.Cell) + 1;
            return lg;
        }

        private void FrameAt(ref PanoramaState st, float az, int w, int h, float2 center, float mul, out float aspect)
        {
            float phi0 = math.clamp(PanoramaRules.PhiFrontDeg * mul, st.Flat != 0 ? 14f : 34f, PanoramaPasses.FrontPitchMaxDeg), phi1 = math.clamp(PanoramaRules.PhiBackDeg * mul, st.Flat != 0 ? 8f : 16f, 30f);
            PanoramaRules.View v = PanoramaRules.MakeView(az, center, st.HLo, phi0, phi1, PanoramaRules.PhiFarDeg);
            float dA = float.MaxValue, dB = float.MinValue;
            for (int i = 0; i < Content.Count; i++)
            {
                PanoContent c = Content.Get(i);
                float d = PanoramaRules.DepthOf(v, c.P.x, c.P.y);
                dA = math.min(dA, d);
                dB = math.max(dB, d);
            }
            v.DA = dA;
            v.DB = dB;
            if (st.Flat != 0)
                v.RampM = PanoramaPasses.FlatRampM;
            v.DMin = dA - (0.30f * (dB - dA) + 200f);
            float dMax = math.max(DMaxOf(v), dB + 500f);
            v.TableCount = (int)math.ceil((dMax - v.DMin) / PanoramaRules.TableStepM) + 2;
            FTab.Resize(v.TableCount);
            CTab.Resize(v.TableCount);
            PanoramaRules.BuildTables(v, ref FTab, ref CTab);
            float lMin = float.MaxValue, lMax = float.MinValue, uMin = float.MaxValue, uMax = float.MinValue;
            for (int i = 0; i < Content.Count; i++)
            {
                PanoContent c = Content.Get(i);
                float d = PanoramaRules.DepthOf(v, c.P.x, c.P.y), l = PanoramaRules.LateralOf(v, c.P.x, c.P.y);
                float g = F.Height(c.P.x, c.P.y);
                lMin = math.min(lMin, l);
                lMax = math.max(lMax, l);
                uMin = math.min(uMin, PanoramaRules.UpOf(ref FTab, ref CTab, v, d, g));
                uMax = math.max(uMax, PanoramaRules.UpOf(ref FTab, ref CTab, v, d, g + c.H));
            }
            float l0 = lMin, l1 = lMax, hTop = st.HHi, hSum = float.MinValue, lSum = 0f;
            for (int i = 0; i <= 64 && st.Part == 0; i++)
                for (int j = 0; j <= 48; j++)
                {
                    float l = math.lerp(l0 - PanoramaPasses.SummitSideM, l1 + PanoramaPasses.SummitSideM, i / 64f), d = math.lerp(dA, dB + PanoramaRules.KeepM, j / 48f);
                    float2 q = PanoramaRules.WorldOf(v, l, d);
                    float hq = F.Height(q.x, q.y);
                    bool inside = l >= l0 && l <= l1;
                    if ((inside || hq > hTop + 5f) && hq > hSum)
                    {
                        hSum = hq;
                        lSum = l;
                    }
                    if (!inside && hq <= hTop + 5f)
                        continue;
                    uMax = math.max(uMax, PanoramaRules.UpOf(ref FTab, ref CTab, v, d, hq));
                    if (!inside)
                    {
                        lMin = math.min(lMin, l);
                        lMax = math.max(lMax, l);
                    }
                }
            // the summit keeps SummitEdgeShare of the frame width from either side edge (Renderer.FrameAt)
            if (hSum > float.MinValue)
                for (int it = 0; it < 2; it++)
                {
                    float room = PanoramaPasses.SummitEdgeShare / (1f - PanoramaPasses.SummitEdgeShare * 1.19f) * 1.19f;
                    lMax = math.max(lMax, lSum + room * (lSum - lMin));
                    lMin = math.min(lMin, lSum - room * (lMax - lSum));
                }
            if (st.RoadBand != 0)
                uMin = PanoramaRoads.BandUMin(uMin, uMax, PanoramaRoads.BandRoadUp(ref RoadPts, ref F, ref FTab, ref CTab, v, st.BaseAt));
            if (st.Framing == PanoramaFraming.Fitted)
            {
                Scratch.Clear();
                int samples = 0;
                for (int i = 0; i < Content.Count; i++)
                {
                    PanoContent c = Content.Get(i);
                    if (c.W <= 0f)
                        continue;
                    Scratch.Add(PanoramaRules.LateralOf(v, c.P.x, c.P.y));
                    Scratch.Add(PanoramaRules.RawUpOf(ref FTab, ref CTab, v, PanoramaRules.DepthOf(v, c.P.x, c.P.y), F.Height(c.P.x, c.P.y)));
                    Scratch.Add(c.W);
                    samples++;
                }
                float band = h * (PanoramaPasses.BottomShareOf(in st) - PanoramaPasses.TopShareOf(in st)) / (w * (1f - 2f * PanoramaPasses.SideShare));
                PanoramaFraming.Squeeze(ref v, ref Scratch, samples, ref BlurC, band, ref lMin, ref lMax, ref uMin, ref uMax);
            }
            float span = uMax - uMin;
            uMin -= 0.02f * span;
            float lPad = 0.04f * (lMax - lMin);
            aspect = (uMax - uMin) / (lMax - lMin + 2f * lPad);
            PanoramaRules.Fit(ref v, lMin - lPad, lMax + lPad, uMin, uMax, w, h, PanoramaPasses.TopShareOf(in st), PanoramaPasses.BottomShareOf(in st), PanoramaPasses.SideShare);
            if (st.Flat != 0)
            {
                // a plain seen flat: its far ground may climb only a little, or it fills the sky as a wall of bands
                float deep = math.max(dMax - dB - v.RampM, 1f);
                v.Phi2 = math.min(v.Phi2, math.asin(math.saturate(PanoramaPasses.FlatFarShare * h / (v.Scale * deep))));
                PanoramaRules.BuildTables(v, ref FTab, ref CTab);
            }
            if (st.Framing == PanoramaFraming.Fitted && (v.FrontDrop = PanoramaFraming.FrontShort(ref F, ref FTab, ref CTab, v)) > 0f)
                PanoramaRules.BuildTables(v, ref FTab, ref CTab);
            st.ContentTopShare = (v.RowBase - uMax * v.Scale) / h;
            if (FarTooBig(st, v, dB, dMax, w, h))
            {
                float lo = 0.05f, hi = v.K;
                for (int it = 0; it < 12; it++)
                {
                    v.KFar = (lo + hi) * 0.5f;
                    PanoramaRules.BuildTables(v, ref FTab, ref CTab);
                    if (FarTooBig(st, v, dB, dMax, w, h))
                        hi = v.KFar;
                    else
                        lo = v.KFar;
                }
                v.KFar = lo;
                PanoramaRules.BuildTables(v, ref FTab, ref CTab);
            }
            st.V = v;
        }

        /// <summary>The backdrop bend's test (FrameAt's FarTooBig): the far range over FarBandShare of the height above the resort (75th
        /// percentile of 65 columns) or its peak inside the sky margin.</summary>
        private bool FarTooBig(in PanoramaState st, in PanoramaRules.View v, float dB, float dMax, int w, int h)
        {
            float l0 = PanoramaRules.LateralAt(v, 0f), l1 = PanoramaRules.LateralAt(v, w);
            Scratch.Resize(65);
            float top = float.MaxValue;
            for (int i = 0; i <= 64; i++)
            {
                float l = math.lerp(l0, l1, i / 64f);
                float near = float.MaxValue, far = float.MaxValue;
                for (int j = 0; j <= 48; j++)
                {
                    float d = math.lerp(v.DMin, dB + PanoramaRules.KeepM, j / 48f);
                    float2 q = PanoramaRules.WorldOf(v, l, d);
                    near = math.min(near, v.RowBase - PanoramaRules.UpOf(ref FTab, ref CTab, v, d, F.Height(q.x, q.y)) * v.Scale);
                }
                for (int j = 1; j <= 96; j++)
                {
                    float d = dB + PanoramaRules.KeepM + (dMax - dB - PanoramaRules.KeepM) * (j / 96f) * (j / 96f);
                    float2 q = PanoramaRules.WorldOf(v, l, d);
                    far = math.min(far, v.RowBase - PanoramaRules.UpOf(ref FTab, ref CTab, v, d, F.Height(q.x, q.y)) * v.Scale);
                }
                Scratch.Set(i, math.max(0f, math.min(near, h) - far));
                top = math.min(top, far);
            }
            SortScratch(65);
            return top < (st.Sky > 0f ? 0.6f * PanoramaPasses.TopShareOf(in st) : PanoramaPasses.SkyMarginShare) * h || Scratch.Get(48) > PanoramaPasses.FarBandShare * h;
        }

        /// <summary>The sun's side for a view (SunSide): the side that puts more trail length in direct sun (left wins ties within 5 %).</summary>
        private float SunSide(in PanoramaRules.View v)
        {
            float best = -1f, side = -1f;
            for (int s = 0; s < 2; s++)
            {
                float sign = s == 0 ? -1f : 1f;
                float3 sun = PanoramaRules.SunDir(v.AzDeg, sign);
                float lit = 0f, total = 0f;
                for (int i = 0; i < Content.Count; i += 2)
                {
                    PanoContent c = Content.Get(i);
                    if (c.Trail < 0)
                        continue;
                    total += c.LenM;
                    if (PanoramaRules.Direct(PanoramaRules.LightCell(ref F, c.P.x, c.P.y, 6f, sun)) >= 0.45f)
                        lit += c.LenM;
                }
                float share = total > 0f ? lit / total : 0f;
                if (share > best + (sign > 0f ? 0.05f : 0f))
                {
                    best = share;
                    side = sign;
                }
            }
            return side;
        }

        // ==== march, light, shade =========================================================================================================

        /// <summary>One screen column (March).</summary>
        public void MarchColumn(in PanoramaState st, int c)
        {
            if (st.Ok == 0 || c >= st.V.Width)
                return;
            ColSamples.Set(c, PanoramaRules.MarchColumn(ref F, ref FTab, ref CTab, st.V, c, st.DMax, ref Depth, ref Wx, ref Wz, ref Wh));
        }

        /// <summary>One light-grid row (LightGrid.Build): cells the frame cannot show stay 0, as the host's fresh array.</summary>
        public void LightRow(in PanoramaState st, bool main, int rr)
        {
            if (st.Ok == 0 || (main ? st.HasLMain : st.HasLBack) == 0)
                return;
            PanoGrid lg = main ? st.LMain : st.LBack;
            if (rr >= lg.Rows)
                return;
            PanoramaRules.View v = st.V;
            float3 sun = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float span = math.max(lg.Cell, main ? 6f : 24f);
            float lMin = PanoramaRules.LateralAt(v, 0f) - 80f, lMax = PanoramaRules.LateralAt(v, v.Width) + 80f;
            for (int c = 0; c < lg.Cols; c++)
            {
                int i = (rr * lg.Cols + c) * PanoramaPasses.LightStride;
                float x = lg.MinX + c * lg.Cell, z = lg.MinZ + rr * lg.Cell;
                float l = PanoramaRules.LateralOf(v, x, z), d = PanoramaRules.DepthOf(v, x, z);
                PanoramaRules.LightSample o = default;
                if (!(l < lMin || l > lMax || d < v.DMin - 80f))
                    o = PanoramaRules.LightCell(ref F, x, z, span, sun);
                if (main)
                {
                    LMain.Set(i, o.Tone);
                    LMain.Set(i + 1, o.Lit);
                    LMain.Set(i + 2, o.Open);
                    LMain.Set(i + 3, o.SlopeDeg);
                    LMain.Set(i + 4, o.Bounce);
                    LMain.Set(i + 5, o.Fall.x);
                    LMain.Set(i + 6, o.Fall.y);
                }
                else
                {
                    LBack.Set(i, o.Tone);
                    LBack.Set(i + 1, o.Lit);
                    LBack.Set(i + 2, o.Open);
                    LBack.Set(i + 3, o.SlopeDeg);
                    LBack.Set(i + 4, o.Bounce);
                    LBack.Set(i + 5, o.Fall.x);
                    LBack.Set(i + 6, o.Fall.y);
                }
            }
        }

        private static bool LInside(in PanoGrid g, float x, float z) => x >= g.MinX && z >= g.MinZ && x <= g.MinX + (g.Cols - 1) * g.Cell && z <= g.MinZ + (g.Rows - 1) * g.Cell;

        private static PanoramaRules.LightSample LAt(ref TF l, in PanoGrid g, float x, float z)
        {
            float gx = math.clamp((x - g.MinX) / g.Cell, 0f, g.Cols - 1.001f), gz = math.clamp((z - g.MinZ) / g.Cell, 0f, g.Rows - 1.001f);
            int x0 = (int)gx, z0 = (int)gz;
            float tx = gx - x0, tz = gz - z0;
            int s = PanoramaPasses.LightStride;
            int i00 = (z0 * g.Cols + x0) * s, i10 = i00 + s, i01 = i00 + g.Cols * s, i11 = i01 + s;
            float w00 = (1f - tx) * (1f - tz), w10 = tx * (1f - tz), w01 = (1f - tx) * tz, w11 = tx * tz;
            return new PanoramaRules.LightSample
            {
                Tone = l.Get(i00) * w00 + l.Get(i10) * w10 + l.Get(i01) * w01 + l.Get(i11) * w11,
                Lit = l.Get(i00 + 1) * w00 + l.Get(i10 + 1) * w10 + l.Get(i01 + 1) * w01 + l.Get(i11 + 1) * w11,
                Open = l.Get(i00 + 2) * w00 + l.Get(i10 + 2) * w10 + l.Get(i01 + 2) * w01 + l.Get(i11 + 2) * w11,
                SlopeDeg = l.Get(i00 + 3) * w00 + l.Get(i10 + 3) * w10 + l.Get(i01 + 3) * w01 + l.Get(i11 + 3) * w11,
                Bounce = l.Get(i00 + 4) * w00 + l.Get(i10 + 4) * w10 + l.Get(i01 + 4) * w01 + l.Get(i11 + 4) * w11,
                Fall = new float2(l.Get(i00 + 5) * w00 + l.Get(i10 + 5) * w10 + l.Get(i01 + 5) * w01 + l.Get(i11 + 5) * w11,
                                  l.Get(i00 + 6) * w00 + l.Get(i10 + 6) * w10 + l.Get(i01 + 6) * w01 + l.Get(i11 + 6) * w11),
            };
        }

        private static PanoramaRules.LightSample LDefault => new PanoramaRules.LightSample { Tone = PanoramaRules.ToneFlat, Lit = 1f, Open = 1f, Bounce = 0.5f };

        /// <summary>Aerial perspective by depth (Renderer.FogOf).</summary>
        public static float FogOf(in PanoramaRules.View v, float d) =>
            0.14f * math.saturate((d - v.DA) / math.max(v.DB - v.DA, 1f)) + 0.22f * math.smoothstep(v.DB + PanoramaRules.KeepM, v.DB + PanoramaRules.KeepM + 2600f, d);

        public static float FarDepthOf(in PanoramaRules.View v, float d, float dMax) =>
            math.saturate((d - v.DB - PanoramaRules.KeepM - 900f) / math.max(dMax - v.DB - PanoramaRules.KeepM - 900f, 1f));

        public float FarFogOf(in PanoramaRules.View v, float d, float dMax, float x, float z, float h)
        {
            float valley = 1f - math.smoothstep(0f, PanoramaRules.ValleyHazeM, h - ValleyAt(x, z));
            return 0.06f + 0.30f * FarDepthOf(v, d, dMax) + 0.34f * valley * (0.5f + 0.5f * FarDepthOf(v, d, dMax));
        }

        public static float FarOf(in PanoramaRules.View v, float d) => math.smoothstep(v.DB + PanoramaRules.KeepM, v.DB + PanoramaRules.KeepM + 900f, d);

        public static float BrushAt(float u, float vv) => PanoramaRules.Noise(u / 7f, vv / 26f, 1u) * 0.6f + PanoramaRules.Noise(u / 22f, vv / 70f, 2u) * 0.4f;

        public static float StreakAt(float u, float vv) => PanoramaRules.Noise(u / 14f, vv / 60f, 8u) * 0.7f + PanoramaRules.Noise(u / 40f, vv / 140f, 9u) * 0.3f;

        /// <summary>The skyline (Shade's first loops, one job): the horizon row, the first ground row per column and its smoothing.</summary>
        public void Skyline(ref PanoramaState st)
        {
            if (st.Ok == 0)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            st.Horizon = math.clamp(v.RowBase - PanoramaRules.UpOf(ref FTab, ref CTab, v, st.DMax, v.HRef) * v.Scale, 0.15f * h, h);
            int samples = 0;
            for (int c = 0; c < w; c++)
            {
                samples += (int)ColSamples.Get(c);
                int row = 0;
                while (row < h && PanoramaRules.IsSky(Depth.Get(row * w + c)))
                    row++;
                Sky.Set(c, row);
            }
            st.Samples = samples;
            int sr = math.max(1, w / 24);
            for (int c = 0; c < w; c++)
            {
                float sum = 0f;
                int n = 0;
                for (int k = math.max(0, c - sr); k <= math.min(w - 1, c + sr); k++)
                {
                    sum += Sky.Get(k);
                    n++;
                }
                SkyS.Set(c, sum / n);
            }
        }

        /// <summary>Canopy light at a plan point (Renderer.Canopy).</summary>
        public float Canopy(in PanoramaState st, float x, float z, float2 toSun)
        {
            float b = 0f;
            if (st.HasLMain != 0 && LInside(st.LMain, x, z))
            {
                b = PanoramaRules.Direct(LAt(ref LMain, st.LMain, x, z)) * 0.4f;
                b += PanoramaRules.Direct(LAt(ref LMain, st.LMain, x + 30f, z)) * 0.15f + PanoramaRules.Direct(LAt(ref LMain, st.LMain, x - 30f, z)) * 0.15f;
                b += PanoramaRules.Direct(LAt(ref LMain, st.LMain, x, z + 30f)) * 0.15f + PanoramaRules.Direct(LAt(ref LMain, st.LMain, x, z - 30f)) * 0.15f;
            }
            else
                b = PanoramaRules.ToneFlat;
            float edge = ForestAt(st, x - toSun.x * 24f, z - toSun.y * 24f) - ForestAt(st, x + toSun.x * 24f, z + toSun.y * 24f);
            float patch = 0.5f + 1.3f * (0.65f * PanoramaRules.Noise(x / 70f, z / 70f, 19u) + 0.35f * PanoramaRules.Noise(x / 200f, z / 200f, 29u) - 0.5f);
            return PanoramaRules.CanopyLight(b, edge, patch);
        }

        /// <summary>1 = no snow at a point of the resort (PanoramaSummer.BareAt), its trails left out.</summary>
        private float BareOf(in PanoramaState st, float x, float z, float y) =>
            st.Bare <= 0f ? 0f : PanoramaSummer.BareAt(st.Bare, (y - st.HLo) / math.max(st.HHi - st.HLo, 1f), x, z, 0f);

        /// <summary>One image row (Renderer.Shade): sky with clouds, or the painted ground. Writes Img and the per-pixel inputs of the
        /// screen passes (sky pixels get 0, as the host's fresh arrays).</summary>
        public void ShadeRow(in PanoramaState st, int row)
        {
            if (st.Ok == 0 || row >= st.V.Height)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float3 sun3 = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float2 toSun = math.normalizesafe(new float2(sun3.x, sun3.z));
            float dMax = st.DMax, horizon = st.Horizon;
            float range = st.HHi - st.HLo;
            for (int c = 0; c < w; c++)
            {
                int i = row * w + c;
                float d = Depth.Get(i);
                if (PanoramaRules.IsSky(d))
                {
                    float r01 = row / math.max(horizon, 1f), k = w / 1024f;
                    float n = PanoramaRules.Noise(c / (260f * k), row / (70f * k), 3u) * 0.6f + PanoramaRules.Noise(c / (90f * k), row / (34f * k), 5u) * 0.28f +
                              PanoramaRules.Noise(c / (30f * k), row / (14f * k), 6u) * 0.12f;
                    float above = (SkyS.Get(c) - row) / (0.16f * h);
                    float band = math.smoothstep(-0.1f, 0.2f, above) * (1f - math.smoothstep(0.4f, 0.85f, above));
                    float cloud = math.smoothstep(0.52f, 0.62f, n * band + 0.08f) * st.Style.Clouds;
                    float baseShade = (1f - math.smoothstep(0.1f, 0.7f, above)) * 0.75f + (0.62f - math.min(n, 0.62f)) * 0.9f;
                    Img.Set(i, PanoramaRules.SkyColor(r01, above, cloud, baseShade, n, st.Style));
                    LitPx.Set(i, 0f);
                    GPx.Set(i, 0f);
                    CanopyPx.Set(i, 0f);
                    SparsePx.Set(i, 0f);
                    continue;
                }
                float x = Wx.Get(i), z = Wz.Get(i), hh = Wh.Get(i);
                PanoramaRules.LightSample L = st.HasLMain != 0 && LInside(st.LMain, x, z) && F.InMain(x, z) ? LAt(ref LMain, st.LMain, x, z)
                    : st.HasLBack != 0 ? LAt(ref LBack, st.LBack, x, z) : LDefault;
                LitPx.Set(i, L.Lit);
                TrailAt(st, x, z, out float g, out float nat, out float bowl, out int _);
                float snowTrail = 0f;
                if (st.Sky > 0f)
                    TrailSoft(st, x, z, out g, out nat, out bowl, out snowTrail);
                GPx.Set(i, g);
                float bare = 0f, meadow = 0f;
                if (st.Bare > 0f)
                {
                    bare = PanoramaSummer.BareAt(st.Bare, (hh - st.HLo) / math.max(range, 1f), x, z, math.clamp((L.Tone - PanoramaRules.ToneFlat) * 1.6f, -1f, 1f));
                    bare *= 1f - math.smoothstep(0.3f, 0.7f, snowTrail);
                    meadow = 0.6f * PanoramaRules.Noise(x / 190f, z / 190f, 73u) + 0.4f * PanoramaRules.Noise(x / 62f, z / 62f, 74u);
                }
                float fl = math.length(L.Fall);
                float2 fall = fl > 0.02f ? L.Fall / fl : new float2(0f, -1f);
                PanoramaRules.FallFrames(x, z, fall, out float u, out float vv, out float u1, out float v1, out float fw);
                float far = FarOf(v, d);
                float cover = CoverAt(st, x, z);
                if (far > 0f)
                {
                    float line = st.HHi + 120f + 160f * (PanoramaRules.Noise(x / 900f, z / 900f, 41u) - 0.5f);
                    float farCover = (1f - math.smoothstep(line - 80f, line + 80f, hh)) * math.smoothstep(0.35f, 0.6f, PanoramaRules.Noise(x / 380f, z / 380f, 42u));
                    cover = math.lerp(cover, farCover * 0.9f, far);
                }
                // water (PanoramaRules water section): no forest, stand or canopy on it
                float2 wat = F.Water(x, z);
                float water = F.HasW != 0 ? PanoramaRules.WaterCover(wat.x) : 0f;
                float dry = 1f - water;
                cover *= dry;
                float stand = far < 1f ? StandAt(st, x, z) * dry : 0f;
                float canopy = 0f, standShadow = 0f;
                if (far < 1f && (cover > 0.02f || stand > 0.02f))
                    canopy = Canopy(st, x, z, toSun) * dry;
                if (far < 1f && cover < 0.9f)
                {
                    float ser = 0.75f + 0.5f * PanoramaRules.Noise(x / 7f, z / 7f, 13u);
                    for (float t = 4f; t <= PanoramaRules.StandShadowM * ser; t += 5f)
                        standShadow = math.max(standShadow, math.smoothstep(0.35f, 0.7f, CoverAt(st, x + toSun.x * t, z + toSun.y * t)) * (1f - 0.35f * t / PanoramaRules.StandShadowM));
                }
                CanopyPx.Set(i, canopy);
                float sparse = PanoramaRules.Sparse(PanoramaRules.Noise(x / 70f, z / 70f, 19u)) * (1f - far) * dry;
                SparsePx.Set(i, sparse);
                float wind = 0f, glint = 0f;
                if (water > 0f)
                    PanoramaRules.WaterStreaks(v, x, z, out wind, out glint);
                var s = new PanoramaRules.Surface
                {
                    Tone = L.Tone,
                    Lit = L.Lit,
                    Open = L.Open,
                    SlopeDeg = L.SlopeDeg,
                    Bounce = L.Bounce,
                    HeightShare = math.saturate((hh - st.HLo) / range),
                    Cover = cover,
                    Stand = stand,
                    Scallop = PanoramaRules.Noise(x / 12f, z / 12f, 31u) * 0.6f + PanoramaRules.Noise(x / 30f, z / 30f, 32u) * 0.4f,
                    ConiferShare = far < 1f ? ConiferShareAt(st, x, z) : 0f,
                    Groomed = g,
                    Natural = nat,
                    Bowl = bowl,
                    Fog = far > 0f ? math.lerp(FogOf(v, d), FarFogOf(v, d, dMax, x, z, hh), far) : FogOf(v, d),
                    FarDepth = FarDepthOf(v, d, dMax),
                    Far = far,
                    Brush = math.lerp(BrushAt(u, vv), BrushAt(u1, v1), fw),
                    Streak = math.lerp(StreakAt(u, vv), StreakAt(u1, v1), fw),
                    PxPerM = v.Scale,
                    Canopy = canopy,
                    StandShadow = standShadow,
                    Sparse = sparse,
                    Fine = PanoramaRules.Noise(x / 4f, z / 7f, 4u),
                    Rock = PanoramaRocks.At(ref F, ref Depth, ref Wx, ref Wz, ref Wh, i, v, L, toSun, math.max(far, water), st.Style.Rock),
                    Water = water,
                    WaterOpen = water > 0f ? math.max(PanoramaRules.WaterOpenShare(wat), bare) : 0f,
                    WaterDeep = water > 0f ? PanoramaRules.WaterDeepShare(wat.x) : 0f,
                    WindStreak = wind,
                    Glint = glint,
                    WaterFar = water > 0f ? PanoramaRules.WaterFarShare(d, dMax) : 0f,
                    Bare = bare,
                    Meadow = meadow,
                    Fall = st.Fall,
                    RangeM = range,
                };
                Img.Set(i, PanoramaRules.GroundColor(s, st.Style));
            }
        }

        private static float Crest(in PanoramaState st, float x01, int layer, uint seed) =>
            st.Sky > 0f ? PanoramaRules.CalmRidgeProfile(x01, layer, seed) : PanoramaRules.SynthRidgeProfile(x01, layer, seed);

        /// <summary>Distant ranges in every view (Renderer.SynthRidges, one job).</summary>
        public void SynthRidges(ref PanoramaState st)
        {
            st.SynthRidge = 0;
            if (st.Ok == 0)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float beyond = v.DB + PanoramaRules.KeepM;
            int cols = 0, real = 0;
            for (int x = 0; x < w; x++)
            {
                int y = (int)Sky.Get(x);
                if (y >= h)
                    continue;
                cols++;
                if (Depth.Get(y * w + x) > beyond)
                    real++;
            }
            if (cols == 0 || real >= PanoramaRules.SynthNeedShare * cols)
                return;
            Scratch.Clear();
            for (int x = 0; x < w; x++)
                if ((int)Sky.Get(x) < h)
                    Scratch.Add(Sky.Get(x));
            int nRows = Scratch.Count;
            SortScratch(nRows);
            float baseY = Scratch.Get((int)(nRows * 0.3f));
            float sunSide = v.SunSign;
            for (int layer = 0; layer < PanoramaRules.SynthLayers; layer++)
            {
                // three layers, each lower, darker and more modeled toward the viewer (PanoramaRules.SynthRidgeColor)
                float lt = layer / (PanoramaRules.SynthLayers - 1f);
                float lift = math.lerp(PanoramaRules.SynthFarLift, PanoramaRules.SynthNearLift, lt);
                float amp = math.lerp(PanoramaRules.SynthFarAmp, PanoramaRules.SynthNearAmp, lt);
                uint seed = 61u + (uint)layer;
                for (int x = 0; x < w; x++)
                {
                    float fx = x / (float)w;
                    float n = Crest(st, fx, layer, seed);
                    float top = baseY - h * (lift + amp * n);
                    float range = math.max(baseY + h * 0.02f - top, 2f);
                    for (int y = math.max(0, (int)math.floor(top)); y < h; y++)
                    {
                        int i = y * w + x;
                        if (!PanoramaRules.IsSky(Depth.Get(i)))
                            break;
                        float cover = math.saturate(y + 1f - top);
                        float below = (y - top) / range;
                        float dw = PanoramaRules.SynthFlankWindow.x + PanoramaRules.SynthFlankWindow.y * below;
                        float slope = (Crest(st, fx + dw, layer, seed) - Crest(st, fx - dw, layer, seed)) / (2f * dw) * 0.01f;
                        float3 c = PanoramaRules.SynthRidgeColor(layer, fx, below, -slope * sunSide, seed, st.Framing == PanoramaFraming.Fitted, st.Style, st.Bare, st.Sky > 0f);
                        Img.Set(i, math.lerp(Img.Get(i), c, cover));
                    }
                }
            }
            st.SynthRidge = 1;
        }

        /// <summary>A thin far band (Renderer.FarBand, one job after SynthRidges): where the real terrain beyond the resort shows
        /// only as a thin band above its silhouette, paint it as the foot of a distant range (a synthesized crest on its top, the mid
        /// layer's modeling over it), the weight smoothed across columns. Uses BlurA..D as column scratch (free after Prepare2).</summary>
        public void FarBand(in PanoramaState st)
        {
            if (st.Ok == 0)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float beyond = v.DB + PanoramaRules.KeepM;
            BlurA.Resize(w);
            BlurB.Resize(w);
            BlurC.Resize(w);
            BlurD.Resize(w);
            for (int x = 0; x < w; x++)
            {
                int y = 0;
                while (y < h && PanoramaRules.IsSky(Depth.Get(y * w + x)))
                    y++;
                BlurA.Set(x, y);
                int e = y;
                while (e < h && !PanoramaRules.IsSky(Depth.Get(e * w + x)) && Depth.Get(e * w + x) > beyond)
                    e++;
                BlurB.Set(x, e);
                BlurC.Set(x, e > y && e < h ? 1f - math.smoothstep(PanoramaPasses.FarBandThin * h, PanoramaPasses.FarBandFull * h, e - y) : 0f);
            }
            int rad = math.max(2, w / 60);
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                int n = 0;
                for (int k = -rad; k <= rad; k++)
                    if (x + k >= 0 && x + k < w)
                    {
                        sum += BlurC.Get(x + k);
                        n++;
                    }
                BlurD.Set(x, sum / n);
            }
            float sunSide = v.SunSign;
            const int layer = 1;   // the mid layer (the near one walls the summit in)
            const uint seed = 71u;
            // the crest runs on over columns whose far terrain is just hidden: without them the crest stands there as pillars
            bool joined = st.Framing == PanoramaFraming.Fitted;
            for (int x = 0; x < w; x++)
            {
                float wgt = BlurD.Get(x);
                int first = (int)BlurA.Get(x), end = (int)BlurB.Get(x);
                if (wgt <= 0.01f || end <= first && !joined)
                    continue;
                float fx = x / (float)w;
                float crest = first - h * PanoramaPasses.FarBandPeak * wgt * Crest(st, fx, layer, seed);
                float range = math.max(end - crest, 2f);
                for (int y = math.max(0, (int)math.floor(crest)); y < end; y++)
                {
                    int i = y * w + x;
                    bool sky = PanoramaRules.IsSky(Depth.Get(i));
                    if (!sky && Depth.Get(i) <= beyond)
                        break;
                    float below = (y - crest) / range * 0.6f;
                    float dw = PanoramaRules.SynthFlankWindow.x + PanoramaRules.SynthFlankWindow.y * below;
                    float slope = (Crest(st, fx + dw, layer, seed) - Crest(st, fx - dw, layer, seed)) / (2f * dw) * 0.01f;
                    float3 c = PanoramaRules.SynthRidgeColor(layer, fx, below, -slope * sunSide, seed, joined, st.Style, st.Bare, st.Sky > 0f);
                    float a = sky ? math.saturate(y + 1f - crest) : 0.85f * wgt;
                    Img.Set(i, math.lerp(Img.Get(i), c, a));
                }
            }
        }

        private float GAt(int x, int y, int w, int h) => x < 0 || y < 0 || x >= w || y >= h ? 0f : GPx.Get(y * w + x);

        /// <summary>One row of the swath edges (Renderer.SwathEdges).</summary>
        public void SwathEdgeRow(in PanoramaState st, int y)
        {
            if (st.Ok == 0 || y >= st.V.Height)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float3 sun = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float2 toSun = math.normalizesafe(new float2(sun.x, sun.z));
            float2 sd = math.normalizesafe(new float2(math.dot(toSun, v.Right), -math.dot(toSun, v.Fwd) * math.sin(v.Phi0)));
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (PanoramaRules.IsSky(Depth.Get(i)))
                    continue;
                float gHere = GPx.Get(i);
                float toward = 0f;
                for (int k = 1; k <= (int)PanoramaRules.BermPx; k++)
                    toward = math.max(toward, GAt((int)math.round(x + sd.x * k), (int)math.round(y + sd.y * k), w, h) * (1f - (k - 1) / PanoramaRules.BermPx));
                float g1 = GAt((int)math.round(x + sd.x), (int)math.round(y + sd.y), w, h);
                if (toward <= 0.01f && gHere <= 0.01f)
                    continue;
                Img.Set(i, PanoramaRules.SwathEdge(Img.Get(i), gHere, toward, g1, LitPx.Get(i), st.Style, BareOf(st, Wx.Get(i), Wz.Get(i), Wh.Get(i))));
            }
        }

        /// <summary>One row of the forest mass lifted to the stands' tops (Renderer.ForestMass).</summary>
        public void ForestMassRow(in PanoramaState st, int y)
        {
            if (st.Ok == 0 || y >= st.V.Height)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float beyond = v.DB + PanoramaRules.KeepM;
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float d = Depth.Get(i);
                if (!PanoramaRules.IsSky(d) && d > beyond)
                    continue;
                float dRef = PanoramaRules.IsSky(d) ? v.DB : d;
                float depth01 = math.saturate((dRef - v.DA) / math.max(v.DB - v.DA, 1f));
                float dy = 0.5f * PanoramaRules.TreePx(16f, PanoramaRules.Tab(ref CTab, v, dRef, false), v.Scale, depth01, 0.3f);
                int ys = y + (int)math.round(dy);
                if (ys >= h)
                    continue;
                int j = ys * w + x;
                float ds = Depth.Get(j);
                if (PanoramaRules.IsSky(ds) || ds > beyond)
                    continue;
                float cs = CoverAt(st, Wx.Get(j), Wz.Get(j)) * (1f - GPx.Get(j)) * (1f - F.WaterCoverAt(Wx.Get(j), Wz.Get(j)));   // none on water
                cs += (PanoramaRules.Noise(x / 2.3f, y / 1.7f, 17u) - 0.5f) * 0.45f;
                float a = math.smoothstep(0.50f - st.Style.StandSoft, 0.55f + st.Style.StandSoft, cs) * PanoramaRules.FloorAlpha * (1f - PanoramaRules.SparseFloor * SparsePx.Get(j));
                if (a <= 0f)
                    continue;
                float3 m = math.lerp(PanoramaRules.ForestMass(CanopyPx.Get(j), st.Style) * math.lerp(new float3(1f), st.Style.Summer.Fir, BareOf(st, Wx.Get(j), Wz.Get(j), Wh.Get(j))), st.Style.Haze, FogOf(v, ds));
                Img.Set(i, math.lerp(Img.Get(i), m, a));
            }
        }

        // ==== strokes (Renderer.ForegroundGroups + Strokes, one job) ======================================================================

        /// <summary>Where a point of the ground stands in the picture: x, y (px), 1 = inside it, 1 = in sight. After the frame step, while the
        /// heights and the depth are held.</summary>
        public float4 PlaceOf(in PanoramaState st, float2 at)
        {
            float3 p = PanoramaRules.Project(ref FTab, ref CTab, st.V, at.x, at.y, F.Height(at.x, at.y));
            bool inside = p.x >= 0f && p.y >= 0f && p.x < st.V.Width && p.y < st.V.Height;
            return new float4(p.x, p.y, inside ? 1f : 0f, inside && PointVisible(st.V, p) ? 1f : 0f);
        }

        public bool PointVisible(in PanoramaRules.View v, float3 s)
        {
            int c = (int)math.floor(s.x), row = (int)math.floor(s.y - 0.5f);
            if (c < 0 || c >= v.Width || row < 0 || row >= v.Height)
                return false;
            return PanoramaRules.Visible(Depth.Get(row * v.Width + c), s.z, PanoramaPasses.VisTolM) ||
                   (row + 1 < v.Height && PanoramaRules.Visible(Depth.Get((row + 1) * v.Width + c), s.z, PanoramaPasses.VisTolM));
        }

        private bool FgFree(in PanoramaState st, float2 c, float clear)
        {
            if (ForestAt(st, c.x, c.y) > 0.5f)
                return false;
            if (F.WaterCoverAt(c.x, c.y) > PanoramaPasses.WaterNoFillerCover)
                return false;   // no frame group on water
            for (int k = 0; k < 9; k++)
            {
                float2 q = k == 0 ? c : c + new float2(math.cos(k * 0.785f), math.sin(k * 0.785f)) * clear;
                TrailAt(st, q.x, q.y, out float g, out float nat, out float bowl, out _);
                if (g + nat + bowl > 0.02f)
                    return false;
            }
            for (int l = 0; l < Lifts.Count; l++)
                if (TrailMapRules.DistanceToSegment(c, Lifts.Get(l).Base, Lifts.Get(l).Top) < clear + 10f)
                    return false;
            for (int b = 0; b < Buildings.Count; b++)
                if (math.distance(c, new float2(Buildings.Get(b).X, Buildings.Get(b).Z)) < clear + 30f)
                    return false;
            return true;
        }

        /// <summary>Foreground framing (Renderer.ForegroundGroups): one group in each bottom corner and one between where the
        /// ground is free, anchored FgBelowM toward the viewer, only where the game has trees nearby (the group's kind is theirs: conifer
        /// frames, or bare broadleaf frames); 3-4 clumps, none over a building or station on screen. Appended to Trees (Fg = 1) for
        /// Strokes, removed after. Returns how many.</summary>
        private int ForegroundGroups(ref PanoramaState st)
        {
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float hCon = MedianHeight(false), hBroad = MedianHeight(true);
            float across = PanoramaRules.FgGroupScreen * w / math.max(v.Scale, 1e-3f);
            int added = 0, y = (int)(h * PanoramaRules.FgRow);
            for (int side = 0; side < 3; side++)
            {
                float2 anchor = default;
                bool found = false, broad = false;
                for (int k = 0; k < 12 && !found; k++)
                {
                    float fx = 0.03f + 0.025f * k;
                    int x = (int)((side == 0 ? fx : side == 1 ? 1f - fx : 0.27f + 0.04f * k) * w);
                    int i = y * w + x;
                    if (PanoramaRules.IsSky(Depth.Get(i)))
                        continue;
                    float2 c = new float2(Wx.Get(i), Wz.Get(i)) - v.Fwd * PanoramaRules.FgBelowM;
                    if (!FgFree(st, c, 20f))
                        continue;
                    // never a frame group where the game has no trees nearby; its kind is the nearby trees' kind
                    if (GameTreesNear(c, PanoramaPasses.FgNearM, false) >= PanoramaPasses.FgNearNeed)
                        broad = false;
                    else if (GameTreesNear(c, PanoramaPasses.FgNearM, true) >= PanoramaPasses.FgNearNeed)
                        broad = true;
                    else
                        continue;
                    anchor = c;
                    found = true;
                }
                if (!found)
                    continue;
                float hMed = broad ? hBroad : hCon;
                int nClumps = 3 + (int)(PanoramaRules.Hash01((uint)side * 7u + 3u) * 1.99f);
                for (int cl = 0; cl < nClumps; cl++)
                {
                    uint cs = (uint)(side * 100 + cl);
                    float u = (cl + 0.5f) / nClumps * 2f - 1f + (PanoramaRules.Hash01(cs * 31u + 1u) - 0.5f) * 0.4f;
                    float dv = (PanoramaRules.Hash01(cs * 37u + 2u) - 0.5f) * 2f * PanoramaRules.FgBelowM * 0.8f;
                    float toward = side == 0 ? -u : side == 1 ? u : 0f;
                    float2 cc = anchor + v.Right * (u * across) - v.Fwd * (toward * PanoramaRules.FgBelowM * 0.6f) + v.Fwd * dv;
                    if (GameTreesNear(cc, PanoramaPasses.FgNearM, broad) < PanoramaPasses.FgNearNeed || CoversBuilding(v, cc, hMed))
                        continue;   // a frame clump never hides a building or a station on screen
                    // a clump has its own age; inside it a few big trees and many smaller
                    float clumpMul = 0.72f + 0.5f * PanoramaRules.Hash01(cs * 43u + 5u);
                    int n = broad ? 3 + (int)(PanoramaRules.Hash01(cs * 41u + 3u) * 3.99f) : 5 + (int)(PanoramaRules.Hash01(cs * 41u + 3u) * 6.99f);
                    for (int k = 0; k < n; k++)
                    {
                        uint s2 = cs * 16u + (uint)k;
                        float a = PanoramaRules.Hash01(s2 * 131u + 7u) * 2f * math.PI, rr = PanoramaRules.FgClumpM * math.sqrt(PanoramaRules.Hash01(s2 * 197u + 11u));
                        float2 q = cc + new float2(math.cos(a), math.sin(a)) * rr;
                        if (q.x < F.MG.MinX || q.y < F.MG.MinZ || q.x > F.MG.MaxX || q.y > F.MG.MaxZ || !FgFree(st, q, 4f))
                            continue;
                        float hj = hMed * clumpMul * (0.5f + 0.85f * math.pow(PanoramaRules.Hash01(s2 * 271u + 13u), 1.6f));
                        Trees.Add(new PanoTree { X = q.x, Z = q.y, Y = F.Height(q.x, q.y), HeightM = hj, CrownW = hj * 0.4f, State = 2, Broadleaf = broad ? 1 : 0, Fg = 1 });
                        added++;
                    }
                }
            }
            st.FgTrees = added;
            return added;
        }

        /// <summary>The median height of the live game trees of one kind (Renderer.ForegroundGroups MedianHeight; 18 m without any).</summary>
        private float MedianHeight(bool broadleaf)
        {
            Scratch.Clear();
            for (int t = 0; t < Trees.Count; t++)
            {
                PanoTree tr = Trees.Get(t);
                if ((tr.Broadleaf != 0) == broadleaf && tr.State != PanoramaRules.DeadState && tr.Fg == 0)
                    Scratch.Add(tr.HeightM);
            }
            if (Scratch.Count == 0)
                return 18f;
            SortScratch(Scratch.Count);
            return Scratch.Get(Scratch.Count / 2);
        }

        /// <summary>Live game trees of one kind within <paramref name="radius"/> of c, counted up to FgNearNeed (Renderer.GameTreesNear).</summary>
        private int GameTreesNear(float2 c, float radius, bool broadleaf)
        {
            int n = 0;
            float r2 = radius * radius;
            for (int i = 0; i < Trees.Count; i++)
            {
                PanoTree t = Trees.Get(i);
                if (t.Fg == 0 && (t.Broadleaf != 0) == broadleaf && t.State != PanoramaRules.DeadState && math.distancesq(new float2(t.X, t.Z), c) < r2
                    && ++n >= PanoramaPasses.FgNearNeed)
                    break;
            }
            return n;
        }

        /// <summary>A frame tree's stroke height (Renderer.FgPx): the mid-ground size x FgTreeScale without the mid-ground cap, capped at
        /// 1.4 x the capped size; a bare frame tree FgBareScale larger.</summary>
        private static float FgPx(float heightM, bool broadleaf, float upPerM, float scale) =>
            math.clamp(heightM * PanoramaRules.TreeScale * upPerM * scale, PanoramaRules.TreeMinPx, PanoramaRules.TreeMaxPx * 1.4f) * PanoramaRules.FgTreeScale
            * (broadleaf ? PanoramaPasses.FgBareScale : 1f);

        /// <summary>A frame clump at c (its trees up to 1.5 x hMed tall) would overlap a visible building or station box on screen
        /// (Renderer.CoversBuilding over Renderer.BuildingBoxes).</summary>
        private bool CoversBuilding(in PanoramaRules.View v, float2 c, float hMed)
        {
            float3 sc = PanoramaRules.Project(ref FTab, ref CTab, v, c.x, c.y, F.Height(c.x, c.y));
            float upPerM = PanoramaRules.Tab(ref CTab, v, sc.z, false);
            float tall = FgPx(hMed * 1.5f, false, upPerM, v.Scale), half = PanoramaRules.FgClumpM * v.Scale + 0.4f * tall;
            int nb = Buildings.Count;
            for (int i = 0; i < nb + Stations.Count; i++)
            {
                float4 b = ScreenBox(v, i);
                if (b.x > b.z)
                    continue;   // not in view
                if (b.z > sc.x - half - 12f && b.x < sc.x + half + 12f && b.w > sc.y - tall - 12f && b.y < sc.y + 12f)
                    return true;
            }
            return false;
        }

        /// <summary>Building i (stations after the buildings) as a screen box (min x, min y, max x, max y) of its footprint and roof
        /// (Renderer.BuildingBoxes); an empty box (x over z) when it is off screen or hidden.</summary>
        private float4 ScreenBox(in PanoramaRules.View v, int i)
        {
            int nb = Buildings.Count;
            float2 c;
            float ang;
            float3 dm;
            if (i < nb)
            {
                PanoBuilding pb = Buildings.Get(i);
                c = new float2(pb.X, pb.Z);
                ang = pb.AngleDeg;
                dm = BuildingDims(i);
            }
            else
            {
                PanoStation sn = Stations.Get(i - nb);
                c = sn.P;
                ang = sn.AngDeg;
                dm = StationDims;
            }
            float g = F.Height(c.x, c.y);
            float3 sc = PanoramaRules.Project(ref FTab, ref CTab, v, c.x, c.y, g);
            if (sc.x < -50f || sc.y < -50f || sc.x > v.Width + 50f || sc.y > v.Height + 50f || !PointVisible(v, sc))
                return new float4(1f, 0f, 0f, 0f);
            float a = math.radians(ang);
            float2 ax = new float2(math.cos(a), -math.sin(a)) * (dm.x * 0.5f), az = new float2(math.sin(a), math.cos(a)) * (dm.y * 0.5f);
            float top = dm.z + math.min(dm.x, dm.y) * 0.42f;
            float4 bx = new float4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            for (int q = 0; q < 4; q++)
            {
                float2 p = q == 0 ? c - ax - az : q == 1 ? c + ax - az : q == 2 ? c + ax + az : c - ax + az;
                for (int e = 0; e < 2; e++)
                {
                    float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, p.x, p.y, g + (e == 0 ? 0f : top));
                    bx = new float4(math.min(bx.x, s.x), math.min(bx.y, s.y), math.max(bx.z, s.x), math.max(bx.w, s.y));
                }
            }
            return bx;
        }

        /// <summary>Renderer.LoneSingles: BlurA[i] = 1 for a live open-snow conifer (cover under LoneCover) with no other live game
        /// conifer within LoneClumpM. A cell grid of LoneClumpM over the live game conifers (BlurB cell starts, BlurC tree indices; free
        /// after Prepare2) answers the 3 x 3 cells the host's dictionary reads, keyed the host's way (floor of (x + dx L) / L).</summary>
        private void LoneSingles(in PanoramaState st)
        {
            int n = Trees.Count;
            const float L = PanoramaPasses.LoneClumpM;
            BlurA.Resize(n);
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue, cand = 0;
            for (int i = 0; i < n; i++)
            {
                BlurA.Set(i, 0f);
                PanoTree t = Trees.Get(i);
                if (t.Fg != 0 || t.Broadleaf != 0 || t.State == PanoramaRules.DeadState)
                    continue;
                int cx = (int)math.floor(t.X / L), cz = (int)math.floor(t.Z / L);
                minX = math.min(minX, cx);
                minZ = math.min(minZ, cz);
                maxX = math.max(maxX, cx);
                maxZ = math.max(maxZ, cz);
                cand++;
            }
            if (cand == 0)
                return;
            int cols = maxX - minX + 1, rows = maxZ - minZ + 1;
            BlurB.Resize(cols * rows + 1);
            for (int k = 0; k <= cols * rows; k++)
                BlurB.Set(k, 0f);
            for (int i = 0; i < n; i++)
            {
                PanoTree t = Trees.Get(i);
                if (t.Fg != 0 || t.Broadleaf != 0 || t.State == PanoramaRules.DeadState)
                    continue;
                int cell = ((int)math.floor(t.Z / L) - minZ) * cols + (int)math.floor(t.X / L) - minX;
                BlurB.Set(cell + 1, BlurB.Get(cell + 1) + 1f);
            }
            for (int k = 1; k <= cols * rows; k++)
                BlurB.Set(k, BlurB.Get(k) + BlurB.Get(k - 1));
            BlurC.Resize(cand);
            // fill: BlurD counts per cell while placing (a running offset)
            BlurD.Resize(cols * rows);
            for (int k = 0; k < cols * rows; k++)
                BlurD.Set(k, 0f);
            for (int i = 0; i < n; i++)
            {
                PanoTree t = Trees.Get(i);
                if (t.Fg != 0 || t.Broadleaf != 0 || t.State == PanoramaRules.DeadState)
                    continue;
                int cell = ((int)math.floor(t.Z / L) - minZ) * cols + (int)math.floor(t.X / L) - minX;
                int at = (int)BlurB.Get(cell) + (int)BlurD.Get(cell);
                BlurD.Set(cell, BlurD.Get(cell) + 1f);
                BlurC.Set(at, i);
            }
            for (int i = 0; i < n; i++)
            {
                PanoTree t = Trees.Get(i);
                if (t.Fg != 0 || t.Broadleaf != 0 || t.State == PanoramaRules.DeadState || CoverAt(st, t.X, t.Z) >= PanoramaPasses.LoneCover)
                    continue;
                bool near = false;
                for (int dx = -1; dx <= 1 && !near; dx++)
                    for (int dz = -1; dz <= 1 && !near; dz++)
                    {
                        int cx = (int)math.floor((t.X + dx * L) / L) - minX, cz = (int)math.floor((t.Z + dz * L) / L) - minZ;
                        if (cx < 0 || cz < 0 || cx >= cols || cz >= rows)
                            continue;
                        int cell = cz * cols + cx;
                        for (int k = (int)BlurB.Get(cell), e = (int)BlurB.Get(cell + 1); k < e; k++)
                        {
                            int j = (int)BlurC.Get(k);
                            PanoTree o = Trees.Get(j);
                            if (j != i && math.distancesq(new float2(o.X, o.Z), new float2(t.X, t.Z)) < L * L)
                            {
                                near = true;
                                break;
                            }
                        }
                    }
                BlurA.Set(i, near ? 0f : 1f);
            }
        }

        /// <summary>Renderer.LoneFactor: the open-snow conifer size factor; 0 = a dropped single (LoneSingles first).</summary>
        private float LoneFactor(in PanoTree t, int i, float cover)
        {
            if (t.Fg != 0 || t.Broadleaf != 0 || cover >= PanoramaPasses.LoneCover)
                return 1f;
            float var = 1f + PanoramaPasses.LoneSizeVar * (PanoramaRules.Hash01((uint)i * 193u + 61u) * 2f - 1f);
            if (i < BlurA.Count && BlurA.Get(i) > 0.5f)
                return PanoramaRules.Hash01((uint)i * 211u + 67u) < PanoramaPasses.LoneSingleDrop ? 0f : var * PanoramaPasses.LoneSingleScale;
            return var;
        }

        /// <summary>Where a tree is drawn (Renderer.TreePos): broadleaves move up to BroadleafJitterM by hash.</summary>
        private static float2 TreePos(in PanoTree t, int i)
        {
            if (t.Broadleaf == 0)
                return new float2(t.X, t.Z);
            float2 j = new float2(PanoramaRules.Hash01((uint)i * 613u + 29u), PanoramaRules.Hash01((uint)i * 887u + 41u)) - 0.5f;
            return new float2(t.X, t.Z) + j * 2f * PanoramaRules.BroadleafJitterM;
        }

        /// <summary>A broadleaf is drawn (Renderer.BroadleafDrawn): inside a stand BroadleafDrawShare of them, alone LoneKeep (by hash).</summary>
        private bool BroadleafDrawn(in PanoramaState st, in PanoTree t, int i) =>
            PanoramaRules.Hash01((uint)i * 53u + 3u) < (StandAt(st, t.X, t.Z) >= PanoramaRules.StandWashFrom ? PanoramaRules.BroadleafDrawShare : PanoramaRules.LoneKeep);

        private static float3 Dims(float w, float d, float hgt, bool lodge)
        {
            float k = PanoramaRules.BuildingExaggeration(math.max(w, d), lodge);
            return new float3(w * k, d * k, hgt * k * PanoramaRules.HeightShareOfScale);
        }

        private float3 BuildingDims(int bi)
        {
            PanoBuilding b = Buildings.Get(bi);
            float k = BuildingK.Get(bi);
            return new float3(b.W * k, b.D * k, b.H * k * PanoramaRules.HeightShareOfScale);
        }

        private static float3 StationDims => Dims(17f, 11f, 7f, false);

        private static bool ItemBefore(in PanoItem a, in PanoItem b) => a.D != b.D ? a.D > b.D : a.Index < b.Index;

        private void SortItems()
        {
            int n = Items.Count;
            for (int s = n / 2 - 1; s >= 0; s--)
                SiftItems(s, n);
            for (int e = n - 1; e > 0; e--)
            {
                PanoItem t = Items.Get(0);
                Items.Set(0, Items.Get(e));
                Items.Set(e, t);
                SiftItems(0, e);
            }
        }

        private void SiftItems(int root, int n)
        {
            while (true)
            {
                int c = 2 * root + 1;
                if (c >= n)
                    return;
                if (c + 1 < n && ItemBefore(Items.Get(c), Items.Get(c + 1)))
                    c++;
                if (!ItemBefore(Items.Get(root), Items.Get(c)))
                    return;
                PanoItem t = Items.Get(root);
                Items.Set(root, Items.Get(c));
                Items.Set(c, t);
                root = c;
            }
        }

        // ==== the major roads near the base ========================================================================================

        /// <summary>The kept roads (RoadPts: PanoramaRoads records; the game's snapshot reads them from the net search tree, the host from
        /// extras.json, both through PanoramaRoads.SelectRoads) as thin cased lines on the ground, under the trees, faded out with the
        /// distance from the resort (full within PanoramaRoads.FadeNearM of a lift base or a lodge, none past FadeFarM). A tunnel
        /// stretch (more than RoadTunnelM under the ground) and hidden samples break the line.</summary>
        public void Roads(in PanoramaState st)
        {
            if (st.Ok == 0 || RoadPts.Count < PanoramaRoads.Head)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float kl = (1f + w / 1024f) * 0.5f;
            // every road edge one inked line (InkRoads), all casings in one stroke, then all inks in one: no beads at the 12 m
            // joints, none where two edges meet at a node or cross
            InkRoads(st);
            InkMaskClear(w * h);
            // the parking lots first (their links run under the roads' casings), then the ribbons
            Lots(st, kl);
            Scratch.Clear();
            for (int at = 0; at + 1 < Line.Count; at += 2 + PanoramaRules.InkStride * (int)Line.Get(at + 1))
                Scratch.Add(RoadPts.Get((int)Line.Get(at) + 2));
            PanoramaPasses.StrokeRoads(ref Img, ref GPx, w, h, ref Line, ref Scratch, kl);
            // the corridor of the ribbons and the lots stays in GPx for the tree strokes (Strokes clears it)
            PanoramaPasses.RoadCorridor(ref GPx, w, h, ref Line, kl);
            for (int i = 0; i + PanoramaPlaces.PlaceStride <= Places.Count; i += PanoramaPlaces.PlaceStride)
                if (LotPainted(i, v, kl, out PanoramaRoads.Lot lot, out _))
                    PanoramaPasses.LotCover(ref GPx, ref FTab, ref CTab, ref F, v, lot);
            RoadKeepOn = 1;
        }

        /// <summary>Is the parking place at <paramref name="i"/> (Places offset) painted, and its patch (PanoramaRoads.LotBox, grown
        /// to its least picture size) and road fade? Not when its center is hidden, when it or its point lies under a painted building (M3: a
        /// building's own lot; the roof would cover it), or when it fades out. Lots, the corridor and the overlay ask the same.</summary>
        private bool LotPainted(int i, in PanoramaRules.View v, float kl, out PanoramaRoads.Lot lot, out float fade)
        {
            lot = default;
            fade = 0f;
            if ((int)Places.Get(i) != PanoramaPlaces.KindParking)
                return false;
            float2 p = new float2(Places.Get(i + 1), Places.Get(i + 2));
            lot = PanoramaRoads.LotBox(p, (int)Places.Get(i + 4), ref RoadPts);
            lot = PanoramaPasses.LotSized(ref FTab, ref CTab, ref F, v, lot, kl);
            float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, lot.C.x, lot.C.y, F.Height(lot.C.x, lot.C.y) + 0.3f);
            if (!PointVisible(v, s))
                return false;
            for (int b = 0; b < Buildings.Count && b < BuildingK.Count; b++)
            {
                PanoBuilding bi = Buildings.Get(b);
                float k = BuildingK.Get(b);
                if (PanoramaRoads.UnderRoof(p, bi.X, bi.Z, bi.W, bi.D, bi.AngleDeg, k) || PanoramaRoads.UnderRoof(lot.C, bi.X, bi.Z, bi.W, bi.D, bi.AngleDeg, k))
                    return false;
            }
            float best = float.MaxValue;
            for (int k = 0; k < Lifts.Count; k++)
                best = math.min(best, math.distancesq(Lifts.Get(k).Base, lot.C));
            for (int k = 0; k < Buildings.Count; k++)
                if (Buildings.Get(k).Lodge != 0)
                    best = math.min(best, math.distancesq(new float2(Buildings.Get(k).X, Buildings.Get(k).Z), lot.C));
            fade = PanoramaRoads.FadeK(best < float.MaxValue ? math.sqrt(best) : 1e9f);
            return fade > 0.02f;
        }

        /// <summary>Every parking place record (Places, PanoramaPlaces.KindParking) as a paved patch (PanoramaRoads.LotBox, PaintLot),
        /// when its center shows; faded with the roads (PanoramaRoads.FadeK from the nearest lift base or lodge). Uses Scratch.</summary>
        private void Lots(in PanoramaState st, float kl)
        {
            PanoramaRules.View v = st.V;
            for (int i = 0; i + PanoramaPlaces.PlaceStride <= Places.Count; i += PanoramaPlaces.PlaceStride)
                if (LotPainted(i, v, kl, out PanoramaRoads.Lot lot, out float fade))
                    PanoramaPasses.PaintLot(ref Img, ref GPx, ref FTab, ref CTab, ref F, v, lot, fade, kl, ref Scratch);
        }

        /// <summary>Every road edge's inked line into Line (records: road record offset, count, then count x (x, y, k, width);
        /// k is the fade, -1 where hidden or in a tunnel). Public for the PB-line gate.</summary>
        public void InkRoads(in PanoramaState st)
        {
            Line.Clear();
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float kl = (1f + w / 1024f) * 0.5f;
            // the fade follows the distance from the resort (its lift bases and lodges), not the screen height: the valley road in front
            // of the base stays, a road in the backdrop goes. The anchors sit at the end of Scratch, past the points of the longest road.
            int anchorAt = 4 * PanoramaPasses.RoadMaxFloats / 3;
            Scratch.Resize(anchorAt);
            for (int i = 0; i < Lifts.Count; i++)
            {
                Scratch.Add(Lifts.Get(i).Base.x);
                Scratch.Add(Lifts.Get(i).Base.y);
            }
            for (int i = 0; i < Buildings.Count; i++)
                if (Buildings.Get(i).Lodge != 0)
                {
                    Scratch.Add(Buildings.Get(i).X);
                    Scratch.Add(Buildings.Get(i).Z);
                }
            int anchorEnd = Scratch.Count;
            // each road's free ends (6 floats per record after the anchors)
            PanoramaRoads.EndFlags(ref RoadPts, ref Scratch, anchorEnd);
            int rec = 0;
            for (int at = 0; at + PanoramaRoads.Head <= RoadPts.Count; at = PanoramaRoads.Next(ref RoadPts, at), rec++)
            {
                int n = (int)RoadPts.Get(at);
                float wm = RoadPts.Get(at + 1);
                bool highway = (int)RoadPts.Get(at + 2) == PanoramaRoads.KindHighway;
                int pts = 0;
                for (int i = 0; i < n; i++)
                {
                    int k = at + PanoramaRoads.Head + 3 * i;
                    float x = RoadPts.Get(k), y = RoadPts.Get(k + 1), z = RoadPts.Get(k + 2);
                    float g = F.Height(x, z), hh = math.max(y, g) + 0.3f;
                    float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, x, z, hh);
                    bool ok = y > g - PanoramaPasses.RoadTunnelM && PointVisible(v, s);
                    float3 s2 = PanoramaRules.Project(ref FTab, ref CTab, v, x + v.Right.x * wm, z + v.Right.y * wm, hh);
                    float px = (math.clamp(math.distance(s.xy, s2.xy) * PanoramaPasses.RoadPxPerM, PanoramaPasses.RoadMinPx, PanoramaPasses.RoadMaxPx)
                                + (highway ? PanoramaPasses.RoadHighwayPx : 0f)) * kl;
                    float best = float.MaxValue;
                    for (int q = anchorAt; q + 1 < anchorEnd; q += 2)
                        best = math.min(best, math.distancesq(new float2(Scratch.Get(q), Scratch.Get(q + 1)), new float2(x, z)));
                    float fade = PanoramaRoads.FadeK(best < float.MaxValue ? math.sqrt(best) : 1e9f);
                    Scratch.Set(4 * pts, s.x);
                    Scratch.Set(4 * pts + 1, s.y);
                    Scratch.Set(4 * pts + 2, ok ? fade : -1f);
                    Scratch.Set(4 * pts + 3, px);
                    pts++;
                }
                int head = Line.Count;
                Line.Add(at);
                Line.Add(0f);
                Line.Set(head + 1, PanoramaPasses.InkLine(ref Scratch, 0, n, ref Line, PanoramaPasses.InkStepKl * kl, PanoramaPasses.InkSigmaPx(kl)));
                PanoramaPasses.TaperEnds(ref Line, head + 2, (int)Line.Get(head + 1), Scratch.Get(anchorEnd + 6 * rec + 4) > 0.5f,
                    Scratch.Get(anchorEnd + 6 * rec + 5) > 0.5f, PanoramaPasses.RoadTaperKl * kl);
            }
        }

        /// <summary>The line mask (GPx: free after the forest pass, its last reader) sized to the picture, all zero. InkBlend leaves
        /// it zero again after each stroke.</summary>
        private void InkMaskClear(int px)
        {
            GPx.Resize(px);
            for (int i = 0; i < px; i++)
                GPx.Set(i, 0f);
        }

        /// <summary>The stroke pass (ForegroundGroups, Strokes, the foreground trees removed again): pads, building shadows, tree shadows,
        /// then trees and buildings back to front.</summary>
        public void Strokes(ref PanoramaState st)
        {
            if (st.Ok == 0)
                return;
            int keep = Trees.Count;
            ForegroundGroups(ref st);
            LoneSingles(st);
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            Items.Clear();
            for (int i = 0; i < Trees.Count; i++)
            {
                PanoTree t = Trees.Get(i);
                float2 tp = TreePos(t, i);
                if (F.WaterCoverAt(tp.x, tp.y) > PanoramaPasses.WaterNoObjectCover)
                    continue;   // no tree on water
                float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, tp.x, tp.y, t.Broadleaf != 0 ? F.Height(tp.x, tp.y) : t.Y);
                if (s.x < -20f || s.x > w + 20f || s.y < 0f || s.y > h + (t.Fg != 0 ? 0.3f * h : 30f))
                    continue;
                if (s.y <= h && !PointVisible(v, s))
                    continue;
                if (RoadKeepOn != 0 && s.x >= 0f && s.y >= 0f && s.x < w && s.y < h && GPx.Get((int)s.y * w + (int)s.x) > 0.5f)
                    continue;   // no tree on a road ribbon or a lot
                Items.Add(new PanoItem { D = s.z, Index = i, S = s });
            }
            if (RoadKeepOn != 0)
            {
                InkMaskClear(w * h);   // the corridor's only reader is the loop above
                RoadKeepOn = 0;
            }
            for (int b = 0; b < Buildings.Count; b++)
            {
                PanoBuilding bi = Buildings.Get(b);
                if (F.WaterCoverAt(bi.X, bi.Z) > PanoramaPasses.WaterNoObjectCover)
                    continue;   // no building on water
                float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, bi.X, bi.Z, F.Height(bi.X, bi.Z));
                if (PointVisible(v, s))
                    Items.Add(new PanoItem { D = s.z, Index = -1 - b, S = s });
            }
            for (int k = 0; k < Stations.Count; k++)
            {
                PanoStation sn = Stations.Get(k);
                float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, sn.P.x, sn.P.y, F.Height(sn.P.x, sn.P.y));
                if (PointVisible(v, s))
                    Items.Add(new PanoItem { D = s.z, Index = -1 - Buildings.Count - k, S = s });
            }
            SortItems();
            st.Items = Items.Count;
            float3 sun = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float2 toSun = math.normalizesafe(new float2(sun.x, sun.z));
            float2 shadowDir = -math.normalizesafe(new float2(sun.x, sun.z));
            float shadowPerM = 1f / math.tan(math.radians(PanoramaRules.SunAltDeg));
            float sunSide = math.dot(new float2(sun.x, sun.z), v.Right) < 0f ? -1f : 1f;
            float range = st.HHi - st.HLo;
            // pass 0: base pads, then building shadows
            for (int pass = 0; pass < 2; pass++)
                for (int n = 0; n < Items.Count; n++)
                {
                    PanoItem it = Items.Get(n);
                    if (it.Index >= 0)
                        continue;
                    int bi = -1 - it.Index, sk = bi - Buildings.Count;
                    bool isB = sk < 0;
                    if (isB && Buildings.Get(bi).Shape != PanoramaShapes.House)
                        continue;
                    float2 c;
                    float ang;
                    float3 dm;
                    if (isB)
                    {
                        PanoBuilding b = Buildings.Get(bi);
                        c = new float2(b.X, b.Z);
                        ang = b.AngleDeg;
                        dm = BuildingDims(bi);
                    }
                    else
                    {
                        PanoStation sn = Stations.Get(sk);
                        c = sn.P;
                        ang = sn.AngDeg;
                        dm = StationDims;
                    }
                    float g = F.Height(c.x, c.y), fog = FogOf(v, it.D), bare = BareOf(st, c.x, c.y, g);
                    if (pass == 0)
                        PanoramaRules.PaintBuildingPad(ref Img, ref FTab, ref CTab, v, c.x, c.y, g, dm.x, dm.y, ang, fog, bare);
                    else
                    {
                        float meanH = dm.z + 0.5f * math.min(dm.x, dm.y) * 0.42f;
                        PanoramaRules.PaintBuildingShadow(ref Img, ref FTab, ref CTab, v, c.x, c.y, g, dm.x, dm.y, meanH, ang, sun, fog);
                    }
                }
            // pass 1: the tree shadows on the snow
            for (int n = 0; n < Items.Count; n++)
            {
                PanoItem it = Items.Get(n);
                if (it.Index < 0)
                    continue;
                PanoTree t = Trees.Get(it.Index);
                if (t.State == PanoramaRules.DeadState)
                    continue;
                float upPerM = PanoramaRules.Tab(ref CTab, v, it.D, false);
                if (t.Fg != 0)
                {
                    // the frame's ground contact, a soft cool pool under each tree pushed to the shadow side
                    float fgHp = FgPx(t.HeightM, t.Broadleaf != 0, upPerM, v.Scale);
                    float prx = fgHp * (t.Broadleaf != 0 ? 0.3f : 0.55f);
                    PanoramaRules.PaintContactPool(ref Img, w, h, it.S.x - sunSide * prx * 0.45f, it.S.y + prx * 0.06f, prx, prx * 0.3f, 0.75f, BareOf(st, t.X, t.Z, t.Y));
                    continue;
                }
                float depth01 = math.saturate((it.D - v.DA) / math.max(v.DB - v.DA, 1f));
                float share = math.saturate((t.Y - st.HLo) / range);
                float cT = CoverAt(st, t.X, t.Z);
                if (cT >= 0.6f)
                    continue;
                float lone = LoneFactor(t, it.Index, cT);
                if (lone <= 0f)
                    continue;
                float hp = PanoramaRules.TreePx(t.HeightM, upPerM, v.Scale, depth01, share) * PanoramaRules.SizeMul((uint)it.Index) * PanoramaRules.EdgeBoost * lone;
                float trueM = hp / math.max(upPerM * v.Scale, 1e-3f);
                if (st.Sky > 0f)
                    trueM = math.min(trueM, 2.5f * t.HeightM);
                float2 tip = new float2(t.X, t.Z) + shadowDir * trueM * shadowPerM * (cT < 0.25f ? 1f : 0.6f);
                float3 stp = PanoramaRules.Project(ref FTab, ref CTab, v, tip.x, tip.y, F.Height(tip.x, tip.y));
                float fog = FogOf(v, it.D);
                bool broad = t.Broadleaf != 0;
                if (broad && (StandAt(st, t.X, t.Z) >= PanoramaRules.StandWashFrom || !BroadleafDrawn(st, t, it.Index)))
                    continue;
                float sw = broad ? 1.2f : math.max(hp * 0.45f, 3f);
                PanoramaRules.PaintTreeShadow(ref Img, w, h, it.S.x, it.S.y, stp.x, stp.y, sw, (broad ? 0.3f : 0.85f) * (1f - fog), st.Style, BareOf(st, t.X, t.Z, t.Y));
            }
            // pass 2: trees and buildings, back to front
            int drawn = 0, skipped = 0;
            for (int n = 0; n < Items.Count; n++)
            {
                PanoItem it = Items.Get(n);
                float fog = FogOf(v, it.D);
                if (it.Index >= 0)
                {
                    PanoTree t = Trees.Get(it.Index);
                    float upPerM = PanoramaRules.Tab(ref CTab, v, it.D, false);
                    float depth01 = math.saturate((it.D - v.DA) / math.max(v.DB - v.DA, 1f));
                    float share = math.saturate((t.Y - st.HLo) / range);
                    float cT = CoverAt(st, t.X, t.Z);
                    float interior = cT > PanoramaRules.InteriorCover ? 1f : 0f;
                    float skip = st.Style.Skip + PanoramaRules.SparseSkip * PanoramaRules.Sparse(PanoramaRules.Noise(t.X / 70f, t.Z / 70f, 19u));
                    if (interior > 0f && PanoramaRules.Hash01((uint)it.Index * 71u + 9u) < skip)
                    {
                        skipped++;
                        continue;
                    }
                    float lone = LoneFactor(t, it.Index, cT);
                    if (lone <= 0f)
                        continue;
                    float hp = PanoramaRules.TreePx(t.HeightM, upPerM, v.Scale, depth01, share) * PanoramaRules.SizeMul((uint)it.Index) * (cT < 0.6f ? PanoramaRules.EdgeBoost : 1f) * lone;
                    float stand = StandAt(st, t.X, t.Z), bare = BareOf(st, t.X, t.Z, t.Y);
                    if (t.State == PanoramaRules.DeadState)
                    {
                        if (stand >= PanoramaRules.SnagFromStand && PanoramaRules.Hash01((uint)it.Index * 37u + 5u) < PanoramaRules.DeadKeep)
                            PanoramaRules.PaintSnag(ref Img, w, h, it.S.x, it.S.y + 0.5f, hp, sunSide, fog, st.Style.Haze, (uint)it.Index);
                        continue;
                    }
                    if (t.Fg != 0)
                    {
                        // bare broadleaf frames where the game has broadleaves, conifer frames where it has conifers; a snow bank over the foot
                        float fgHp = FgPx(t.HeightM, t.Broadleaf != 0, upPerM, v.Scale);
                        if (t.Broadleaf != 0 && bare > 0.5f && st.Fall < 1.5f)
                            PanoramaSummer.PaintCrown(ref Img, w, h, it.S.x, it.S.y + 0.5f, fgHp, sunSide, 0.6f, st.Fall, 0f, (uint)it.Index, st.Style);
                        else if (t.Broadleaf != 0)
                            PanoramaRules.PaintBareTree(ref Img, w, h, it.S.x, it.S.y + 0.5f, fgHp, (uint)it.Index);
                        else
                            PanoramaRules.PaintConifer(ref Img, w, h, it.S.x, it.S.y + 0.5f, fgHp, sunSide, 0f, PanoramaRules.FgLight, 0f, 0f, (uint)it.Index, st.Style, bare);
                        if (bare < 0.5f)
                            PanoramaRules.PaintSnowBank(ref Img, w, h, it.S.x, it.S.y + 0.5f, fgHp * (t.Broadleaf != 0 ? 0.3f : 0.85f), sunSide, (uint)it.Index, st.Style);
                    }
                    else if (t.Broadleaf != 0)
                    {
                        if (!BroadleafDrawn(st, t, it.Index))
                            continue;
                        if (bare > 0.5f && st.Fall < 1.5f)
                            PanoramaSummer.PaintCrown(ref Img, w, h, it.S.x, it.S.y + 0.5f, hp * (stand < PanoramaRules.LoneStand ? 0.7f : 0.85f), sunSide, Canopy(st, t.X, t.Z, toSun), st.Fall, fog, (uint)it.Index, st.Style);
                        else
                            PanoramaRules.PaintFan(ref Img, w, h, it.S.x, it.S.y + 0.5f, hp * (stand < PanoramaRules.LoneStand ? PanoramaRules.LoneScale : 1f), fog, st.Style.Haze, (uint)it.Index);
                    }
                    else
                        PanoramaRules.PaintConifer(ref Img, w, h, it.S.x, it.S.y + 0.5f, hp, sunSide, share, Canopy(st, t.X, t.Z, toSun), interior, fog, (uint)it.Index, st.Style, bare);
                    drawn++;
                }
                else if (-1 - it.Index < Buildings.Count)
                {
                    PanoBuilding b = Buildings.Get(-1 - it.Index);
                    float3 dm = BuildingDims(-1 - it.Index);
                    if (b.Shape != PanoramaShapes.House)
                        PanoramaShapes.Paint(ref Img, ref FTab, ref CTab, v, b.Shape, b.X, b.Z, F.Height(b.X, b.Z), dm.z, fog, (uint)(-it.Index), st.Style);
                    else
                        PanoramaRules.PaintBuilding(ref Img, ref FTab, ref CTab, v, b.X, b.Z, F.Height(b.X, b.Z), dm.x, dm.y, dm.z, b.AngleDeg, sun, fog, (uint)(-it.Index), BareOf(st, b.X, b.Z, F.Height(b.X, b.Z)));
                }
                else
                {
                    int k = -1 - it.Index - Buildings.Count;
                    PanoStation sn = Stations.Get(k);
                    float3 dm = StationDims;
                    PanoramaRules.PaintBuilding(ref Img, ref FTab, ref CTab, v, sn.P.x, sn.P.y, F.Height(sn.P.x, sn.P.y), dm.x, dm.y, dm.z, sn.AngDeg, sun, fog, (uint)(1000 + k), BareOf(st, sn.P.x, sn.P.y, F.Height(sn.P.x, sn.P.y)));
                }
            }
            st.TreesDrawn = drawn;
            st.TreesSkipped = skipped;
            Trees.Resize(keep);
        }

        /// <summary>What of the background a label or a small picture would hide, per cell of the picture: 1 = a shore, GroundWater = open water, 0 =
        /// plain ground or sky. After the strokes, while the water is still held.</summary>
        public void GroundMap(in PanoramaState st)
        {
            OvGround.Clear();
            if (st.Print == 0)
                return;
            int w = st.Width, h = st.Height;
            const int n = 4;
            for (int r = 0; r < PanoramaPasses.GroundRows; r++)
                for (int c = 0; c < PanoramaPasses.GroundCols; c++)
                {
                    int wet = 0, all = 0;
                    for (int k = 0; F.HasW != 0 && k < n * n; k++)
                    {
                        int x = math.min(w - 1, (int)((c - 0.5f + 2f * (k % n + 0.5f) / n) * w / PanoramaPasses.GroundCols)), y = math.min(h - 1, (int)((r - 0.5f + 2f * (k / n + 0.5f) / n) * h / PanoramaPasses.GroundRows));
                        if (x < 0 || y < 0 || PanoramaRules.IsSky(Depth.Get(y * w + x)))
                            continue;
                        all++;
                        wet += F.WaterCoverAt(Wx.Get(y * w + x), Wz.Get(y * w + x)) > 0.5f ? 1 : 0;
                    }
                    OvGround.Add(wet == 0 ? 0f : wet == all ? PanoramaPasses.GroundWater : 1f);
                }
        }

        /// <summary>One row of the foreground wash (Renderer.ForegroundWash: the bottom 40 % of the frame).</summary>
        public void ForegroundRow(in PanoramaState st, int y)
        {
            if (st.Ok == 0 || y >= st.V.Height)
                return;
            int w = st.V.Width, h = st.V.Height;
            if (y < (int)(h * 0.6f))
                return;
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                Img.Set(i, PanoramaRules.Foreground(Img.Get(i), x / (float)w, y / (float)h, PanoramaRules.Noise(x / (160f * w / 1024f), 0.5f, 23u), st.Style));
            }
        }

        /// <summary>One row of the paper grain (Renderer.PaperPass: the whole sheet, after the baked lines).</summary>
        public void PaperRow(in PanoramaState st, int y)
        {
            if (st.Ok == 0 || y >= st.V.Height)
                return;
            int w = st.V.Width, h = st.V.Height;
            float k = w / 1024f;
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                Img.Set(i, PanoramaRules.OnPaper(Img.Get(i), x, y, w, h, k, st.Style));
            }
        }

        // ==== lifts =====================================================================================================================

        /// <summary>A lift's supports base to top (Renderer.Supports), into Scratch as (t, x, z, ground, top, tower 0/1) rows sorted by t.
        /// Returns the row count.</summary>
        public int Supports(in PanoramaState st, int l)
        {
            PanoramaRules.View v = st.V;
            float capPx = PanoramaRules.TowerCapPx * v.Width / 1024f;
            PanoLift lift = Lifts.Get(l);
            float2 dir = math.normalizesafe(lift.Top - lift.Base);
            float2 a = lift.Base - dir * PanoramaPasses.StationOffsetM * 0.4f, b = lift.Top + dir * PanoramaPasses.StationOffsetM * 0.4f;
            float len = math.max(math.distance(a, b), 1f);
            Scratch.Clear();
            float ga = F.Height(a.x, a.y), gb = F.Height(b.x, b.y);
            AddSupport(0f, a, ga, ga + PanoramaPasses.StationRopeM, 0f);
            AddSupport(1f, b, gb, gb + PanoramaPasses.StationRopeM, 0f);
            for (int k = 0; k < lift.TwCount; k++)
            {
                float2 tw = Towers.Get(lift.TwFirst + k);
                float t = math.dot(tw - a, b - a) / (len * len);
                if (t <= 0.01f || t >= 0.99f)
                    continue;
                float g = F.Height(tw.x, tw.y);
                float3 sg = PanoramaRules.Project(ref FTab, ref CTab, v, tw.x, tw.y, g);
                float pxPerM = math.max(PanoramaRules.Tab(ref CTab, v, sg.z, false) * v.Scale, 1e-3f);
                AddSupport(t, tw, g, g + math.min(PanoramaRules.TowerM, capPx / pxPerM), 1f);
            }
            // insertion sort by t (stable: the host's distinct t values sort the same)
            int n = Scratch.Count / 6;
            for (int i = 1; i < n; i++)
                for (int j = i; j > 0 && Scratch.Get(j * 6) < Scratch.Get((j - 1) * 6); j--)
                    for (int f = 0; f < 6; f++)
                    {
                        float tmp = Scratch.Get(j * 6 + f);
                        Scratch.Set(j * 6 + f, Scratch.Get((j - 1) * 6 + f));
                        Scratch.Set((j - 1) * 6 + f, tmp);
                    }
            return n;
        }

        private void AddSupport(float t, float2 p, float g, float top, float tower)
        {
            Scratch.Add(t);
            Scratch.Add(p.x);
            Scratch.Add(p.y);
            Scratch.Add(g);
            Scratch.Add(top);
            Scratch.Add(tower);
        }

        /// <summary>Lift towers in the painting (Renderer.LiftLines): a steel stub per visible tower.</summary>
        public void LiftLines(in PanoramaState st)
        {
            if (st.Ok == 0 || st.Print != 0)
                return;
            PanoramaRules.View v = st.V;
            for (int l = 0; l < Lifts.Count; l++)
            {
                if (Lifts.Get(l).Shows == PanoramaParts.LiftPale)
                    continue;
                int n = Supports(st, l);
                for (int k = 0; k < n; k++)
                {
                    if (Scratch.Get(k * 6 + 5) < 0.5f)
                        continue;
                    float px = Scratch.Get(k * 6 + 1), pz = Scratch.Get(k * 6 + 2), g = Scratch.Get(k * 6 + 3), top = Scratch.Get(k * 6 + 4);
                    float3 b0 = PanoramaRules.Project(ref FTab, ref CTab, v, px, pz, g), b1 = PanoramaRules.Project(ref FTab, ref CTab, v, px, pz, top);
                    if (!PointVisible(v, b0))
                        continue;
                    float3 col = math.lerp(PanoramaRules.LiftSteel, st.Style.Haze, FogOf(v, b0.z));
                    PanoramaRules.PaintLine(ref Img, v.Width, v.Height, b0.xy, b1.xy, col, 1.2f, 0.9f);
                }
            }
        }

        // ==== baked lines (Labels.BakeLines, Labels.LiftGeometry) =============================================================================

        /// <summary>Baked line widths at 1024 px wide (px): the trail center line and the lift line (each on a 1 px casing per side).</summary>
        public const float TrailLinePx = PanoramaPasses.TrailInkPx, LiftLinePx = 2f;
        /// <summary>Geo record: screen x, y, depth, visible, tower, rope shadow x, y, shadow visible.</summary>
        private const int GeoStride = 8;

        /// <summary>An open trail's raw screen samples (every <paramref name="stepM"/> m of plan, Labels.AppendInk) into Scratch as
        /// (x, y, k, width): k -1 where the terrain hides the sample, else the forest share there (the ink runs through forest,
        /// only its casing gets quieter). Returns the count.</summary>
        private int TrailSpine(in PanoramaState st, int t, float stepM, float lift, float widthPx)
        {
            PanoramaRules.View v = st.V;
            Scratch.Clear();
            PanoTrail tr = Trails.Get(t);
            int n = tr.Count, segs = n - 1, count = 0;
            for (int i = 0; i < segs; i++)
            {
                float2 a = Pts.Get(tr.First + i), b = Pts.Get(tr.First + i + 1);
                float len = math.distance(a, b);
                int k = math.max(1, (int)math.ceil(len / stepM));
                for (int j = 0; j < k || (i == segs - 1 && j == k); j++)
                {
                    float2 q = math.lerp(a, b, j / (float)k);
                    float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, q.x, q.y, F.Height(q.x, q.y) + lift);
                    bool vis = PointVisible(v, s);
                    Scratch.Add(s.x);
                    Scratch.Add(s.y);
                    Scratch.Add(vis ? math.smoothstep(PanoramaPasses.TrailForestFrom, PanoramaPasses.TrailForestTo, CoverAt(st, q.x, q.y)) : -1f);
                    Scratch.Add(widthPx);
                    count++;
                }
            }
            return count;
        }

        /// <summary>Appends trail <paramref name="t"/>'s inked line to Line (record: trail, count, then count x (x, y, k, width)).</summary>
        private void AppendInk(in PanoramaState st, int t, float kl)
        {
            int n = TrailSpine(st, t, 3f, 0.5f, PanoramaPasses.TrailWidthPx(kl));
            int head = Line.Count;
            Line.Add(t);
            Line.Add(0f);
            Line.Set(head + 1, PanoramaPasses.InkLine(ref Scratch, 0, n, ref Line, PanoramaPasses.InkStepKl * kl, PanoramaPasses.InkSigmaPx(kl)));
        }

        /// <summary>For the PB-line gate: Line holds trail <paramref name="t"/>'s inked line only (as BakeLines draws it). Returns
        /// its point count; the points start at Line[2].</summary>
        public int InkTrail(in PanoramaState st, int t)
        {
            Line.Clear();
            AppendInk(st, t, (1f + st.V.Width / 1024f) * 0.5f);
            return (int)Line.Get(1);
        }

        /// <summary>Lift geometry on the screen (Labels.LiftGeometry): per lift its supports' tops with depth and visibility and the rope
        /// shadow's points (Geo, GeoIdx = first record, count per lift), and the cuts where the farther of two crossing lifts breaks
        /// (Cuts: lift, segment, t).</summary>
        public void LiftGeometry(in PanoramaState st)
        {
            PanoramaRules.View v = st.V;
            float3 sun = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float2 shadowDir = -math.normalizesafe(new float2(sun.x, sun.z));
            float perM = 1f / math.tan(math.radians(PanoramaRules.SunAltDeg));
            Geo.Clear();
            GeoIdx.Clear();
            Cuts.Clear();
            for (int l = 0; l < Lifts.Count; l++)
            {
                int n = Supports(st, l);
                bool link = Lifts.Get(l).Shows == PanoramaParts.LiftBase || Lifts.Get(l).Shows == PanoramaParts.LiftTop;
                GeoIdx.Add(Geo.Count / GeoStride);
                GeoIdx.Add(n);
                for (int k = 0; k < n; k++)
                {
                    float2 p = new float2(Scratch.Get(k * 6 + 1), Scratch.Get(k * 6 + 2));
                    float g = Scratch.Get(k * 6 + 3), top = Scratch.Get(k * 6 + 4);
                    float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, p.x, p.y, top);
                    float2 q = p + shadowDir * (top - g) * perM;
                    float3 sh = PanoramaRules.Project(ref FTab, ref CTab, v, q.x, q.y, F.Height(q.x, q.y));
                    Geo.Add(s.x);
                    Geo.Add(s.y);
                    Geo.Add(s.z);
                    // a link lift's line runs on out of the picture
                    float3 foot = PanoramaRules.Project(ref FTab, ref CTab, v, p.x, p.y, g);
                    Geo.Add(PointVisible(v, foot) || link && !InFrame(v, foot.xy) ? 1f : 0f);
                    Geo.Add(Scratch.Get(k * 6 + 5));
                    Geo.Add(sh.x);
                    Geo.Add(sh.y);
                    Geo.Add(PointVisible(v, sh) ? 1f : 0f);
                }
            }
            int nl = Lifts.Count;
            for (int l1 = 0; l1 < nl; l1++)
                for (int l2 = l1 + 1; l2 < nl; l2++)
                    for (int i = 0; i + 1 < GeoCount(l1) && Lifts.Get(l1).Shows != PanoramaParts.LiftPale && Lifts.Get(l2).Shows != PanoramaParts.LiftPale; i++)
                        for (int j = 0; j + 1 < GeoCount(l2); j++)
                        {
                            if (!SegHit(GeoS(l1, i), GeoS(l1, i + 1), GeoS(l2, j), GeoS(l2, j + 1), out float ta, out float tb))
                                continue;
                            float za = math.lerp(GeoF(l1, i, 2), GeoF(l1, i + 1, 2), ta), zb = math.lerp(GeoF(l2, j, 2), GeoF(l2, j + 1, 2), tb);
                            Cuts.Add(za > zb ? l1 : l2);
                            Cuts.Add(za > zb ? i : j);
                            Cuts.Add(za > zb ? ta : tb);
                        }
        }

        private static bool InFrame(in PanoramaRules.View v, float2 s) => s.x >= 0f && s.y >= 0f && s.x < v.Width && s.y < v.Height;

        /// <summary>Does a building stand by the part of the lift this picture shows?</summary>
        private static bool NearLift(in PanoLift lift, float2 p) =>
            lift.Shows == PanoramaParts.LiftWhole ? TrailMapRules.DistanceToSegment(p, lift.Base, lift.Top) < PanoramaPasses.ContentNearM
            : lift.Shows != PanoramaParts.LiftPale && math.distance(p, lift.Shows == PanoramaParts.LiftBase ? lift.Base : lift.Top) < PanoramaPasses.ContentNearM;

        private int GeoCount(int l) => (int)GeoIdx.Get(l * 2 + 1);

        private float GeoF(int l, int i, int f) => Geo.Get(((int)GeoIdx.Get(l * 2) + i) * GeoStride + f);

        private float2 GeoS(int l, int i) => new float2(GeoF(l, i, 0), GeoF(l, i, 1));

        private bool GeoVis(int l, int i) => GeoF(l, i, 3) > 0.5f;

        /// <summary>Segment intersection on the screen (Labels.SegHit): parameters along each, false when they miss.</summary>
        private static bool SegHit(float2 a0, float2 a1, float2 b0, float2 b1, out float ta, out float tb)
        {
            ta = tb = 0f;
            float2 da = a1 - a0, db = b1 - b0;
            float den = da.x * db.y - da.y * db.x;
            if (math.abs(den) < 1e-6f)
                return false;
            float2 o = b0 - a0;
            ta = (o.x * db.y - o.y * db.x) / den;
            tb = (o.x * da.y - o.y * da.x) / den;
            return ta > 0.02f && ta < 0.98f && tb > 0.02f && tb < 0.98f;
        }

        private float MeanZ(int l)
        {
            int n = GeoCount(l);
            float z = 0f;
            for (int i = 0; i < n; i++)
                z += GeoF(l, i, 2);
            return z / math.max(1, n);
        }

        /// <summary>The baked overlay lines (Labels.BakeLines: they belong to the painting; only text goes to the UI): trail center
        /// lines wherever the terrain shows them (forest included) in the rating color on a light casing (black trails dashed), each lift's rope shadow, the lift lines far to
        /// near (the farther of two crossing lifts breaks), tower ticks and red square terminals. Widths scale with the image.</summary>
        public void BakeLines(in PanoramaState st)
        {
            if (st.Ok == 0)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            float kl = (1f + w / 1024f) * 0.5f;
            float3 halo = PanoramaPasses.TrailHalo;
            // the other parts' trails first: one thin pale stroke, under everything of this part
            Line.Clear();
            for (int t = 0; t < Trails.Count; t++)
                if (Trails.Get(t).Loop == 0 && Trails.Get(t).Pale != 0)
                    AppendInk(st, t, kl);
            if (Line.Count > 0)
            {
                InkMaskClear(w * h);
                int4 pale = PanoramaRules.InkBoxEmpty;
                for (int at = 0; at + 1 < Line.Count; at += 2 + PanoramaRules.InkStride * (int)Line.Get(at + 1))
                    PanoramaRules.InkCoverScaled(ref GPx, w, h, ref Line, at + 2, (int)Line.Get(at + 1), PanoramaParts.PaleAlpha, PanoramaParts.PaleAlpha, PanoramaParts.PaleWidth, 0f, 0f, 0f, ref pale);
                PanoramaRules.InkBlend(ref Img, ref GPx, w, h, pale, PanoramaParts.PaleInk);
            }
            // each open trail one smooth inked line (Line records), painted as one stroke per color: every casing first (so a
            // joining trail's casing never notches the trail it joins), then the green, blue and black inks. The coverage goes into the
            // mask (max per pixel) and blends once: no beads at joints, at junctions or where a line meets itself. The ink runs wherever
            // the terrain shows the trail, forest included (TrailSpine).
            Line.Clear();
            for (int t = 0; t < Trails.Count; t++)
                if (Trails.Get(t).Loop == 0 && Trails.Get(t).Pale == 0 && st.Print == 0)
                    AppendInk(st, t, kl);
            InkMaskClear(w * h);
            // the ink follows the grading scheme of the label marks (PanoTrail.Ink, PanoramaPasses.TrailInkOf): passes 1..InkCount
            for (int pass = 0; pass <= PanoramaPasses.InkCount; pass++)
            {
                int4 box = PanoramaRules.InkBoxEmpty;
                for (int at = 0; at + 1 < Line.Count; at += 2 + PanoramaRules.InkStride * (int)Line.Get(at + 1))
                {
                    int lineInk = PanoramaPasses.InkOf(Trails.Get((int)Line.Get(at))), n = (int)Line.Get(at + 1);
                    if (pass == 0)
                        PanoramaRules.InkCover(ref GPx, w, h, ref Line, at + 2, n, PanoramaPasses.TrailHaloAlpha, PanoramaPasses.TrailHaloForestAlpha, 2f * kl, 0f, 0f, ref box);
                    else if (pass == lineInk)
                    {
                        bool dashed = PanoramaPasses.InkDashed(lineInk);
                        PanoramaRules.InkCover(ref GPx, w, h, ref Line, at + 2, n, PanoramaPasses.TrailInkAlpha, PanoramaPasses.TrailInkAlpha, 0f,
                            dashed ? PanoramaPasses.TrailDashOnKl * kl : 0f, dashed ? PanoramaPasses.TrailDashPeriodKl * kl : 0f, ref box);
                    }
                }
                PanoramaRules.InkBlend(ref Img, ref GPx, w, h, box, pass == 0 ? halo : PanoramaPasses.TrailInk(pass));
            }
            LiftGeometry(st);
            float gap = 4f * kl;
            float3 ink = new float3(34f, 32f, 40f), red = new float3(142f, 27f, 36f), shadow = new float3(70f, 82f, 124f);
            int nl = Lifts.Count;
            for (int l = 0; l < nl; l++)
            {
                if (Lifts.Get(l).Shows != PanoramaParts.LiftPale)
                    continue;
                for (int i = 0; i + 1 < GeoCount(l); i++)
                    if (GeoVis(l, i) && GeoVis(l, i + 1))
                        PanoramaRules.PaintLine(ref Img, w, h, GeoS(l, i), GeoS(l, i + 1), PanoramaParts.PaleInk, LiftLinePx * PanoramaParts.PaleWidth * kl, PanoramaParts.PaleAlpha);
                for (int i = 0; i < GeoCount(l); i++)
                    if (GeoVis(l, i) && GeoF(l, i, 4) < 0.5f)
                    {
                        float2 s = GeoS(l, i), half = new float2(PanoramaParts.PaleStationPx * kl, 0f);
                        PanoramaRules.PaintLine(ref Img, w, h, s - half, s + half, PanoramaParts.PaleInk, 2f * half.x, 1f);
                    }
            }
            if (st.Print != 0)
                return;
            for (int l = 0; l < nl; l++)
                for (int i = 0; i + 1 < GeoCount(l) && Lifts.Get(l).Shows != PanoramaParts.LiftPale; i++)
                    if (GeoF(l, i, 7) > 0.5f && GeoF(l, i + 1, 7) > 0.5f)
                        PanoramaRules.PaintLine(ref Img, w, h, new float2(GeoF(l, i, 5), GeoF(l, i, 6)), new float2(GeoF(l, i + 1, 5), GeoF(l, i + 1, 6)), shadow, LiftLinePx * kl, 0.3f);
            // far lifts first (a stable insertion sort by mean depth, far to near), so a near lift's casing crosses over a far one
            Line.Clear();
            for (int l = 0; l < nl; l++)
            {
                Line.Add(l);
                for (int j = l; j > 0 && MeanZ((int)Line.Get(j)) > MeanZ((int)Line.Get(j - 1)); j--)
                {
                    float tmp = Line.Get(j);
                    Line.Set(j, Line.Get(j - 1));
                    Line.Set(j - 1, tmp);
                }
            }
            for (int o = 0; o < nl; o++)
            {
                int l = (int)Line.Get(o), n = GeoCount(l);
                if (Lifts.Get(l).Shows == PanoramaParts.LiftPale)
                    continue;
                for (int pass = 0; pass < 2; pass++)
                    for (int i = 0; i + 1 < n; i++)
                    {
                        if (!(GeoVis(l, i) && GeoVis(l, i + 1)))
                            continue;
                        float2 a = GeoS(l, i), b = GeoS(l, i + 1);
                        float len = math.max(math.distance(a, b), 1e-3f);
                        Scratch.Clear();
                        Scratch.Add(0f);
                        for (int c = 0; c + 2 < Cuts.Count; c += 3)
                            if ((int)Cuts.Get(c) == l && (int)Cuts.Get(c + 1) == i)
                            {
                                Scratch.Add(math.max(0f, Cuts.Get(c + 2) - gap / len));
                                Scratch.Add(math.min(1f, Cuts.Get(c + 2) + gap / len));
                            }
                        Scratch.Add(1f);
                        SortScratch(Scratch.Count);
                        for (int q = 0; q + 1 < Scratch.Count; q += 2)
                        {
                            float2 q0 = math.lerp(a, b, Scratch.Get(q)), q1 = math.lerp(a, b, Scratch.Get(q + 1));
                            if (math.distance(q0, q1) <= 0.3f)
                                continue;
                            if (pass == 0)
                                PanoramaRules.PaintLine(ref Img, w, h, q0, q1, halo, (LiftLinePx + 2f) * kl, 0.8f);
                            else
                                PanoramaRules.PaintLine(ref Img, w, h, q0, q1, ink, LiftLinePx * kl, 1f);
                        }
                    }
                for (int i = 0; i < n; i++)
                {
                    if (!GeoVis(l, i))
                        continue;
                    float2 s = GeoS(l, i);
                    float2 dir = math.normalizesafe(GeoS(l, math.min(i + 1, n - 1)) - GeoS(l, math.max(i - 1, 0))), nrm = new float2(-dir.y, dir.x);
                    if (GeoF(l, i, 4) > 0.5f)
                        PanoramaRules.PaintLine(ref Img, w, h, s - nrm * 2.6f * kl, s + nrm * 2.6f * kl, ink, 1f * kl, 1f);
                    else
                    {
                        float hs = 2.6f * kl;
                        PanoramaRules.PaintLine(ref Img, w, h, s - new float2(hs + kl, 0f), s + new float2(hs + kl, 0f), halo, 2f * (hs + kl), 1f);
                        PanoramaRules.PaintLine(ref Img, w, h, s - new float2(hs, 0f), s + new float2(hs, 0f), red, 2f * hs, 1f);
                    }
                }
            }
        }

        // ==== P1: the overlay for the hub (no host twin) ===================================================================================


        private static int2 MapUnits(in PanoramaRules.View v, float2 s) =>
            new int2((int)math.round(math.clamp(s.x / v.Width, 0f, 1f) * TrailMapRules.MapUnits), (int)math.round(math.clamp(s.y / v.Height, 0f, 1f) * TrailMapRules.MapUnits));

        private bool RopeShown(in PanoramaRules.View v, int l, int i) => !InFrame(v, GeoS(l, i)) || PointVisible(v, new float3(GeoS(l, i), GeoF(l, i, 2)));

        /// <summary>The supports a printed picture draws of a lift that runs on into another part: from the station it shows until the line leaves
        /// the picture or turns back on the screen (over a ridge and down its far side). Two supports at least.</summary>
        private void PrintedStretch(in PanoramaState st, int l, ref int from, ref int to)
        {
            int shows = Lifts.Get(l).Shows, n = to;
            if (n < 3)
                return;
            if (shows == PanoramaParts.LiftBase)
                for (to = 2; to < n && RunsOn(st.V, l, 0, to - 1, to); to++) { }
            else if (shows == PanoramaParts.LiftTop)
                for (from = n - 2; from > 0 && RunsOn(st.V, l, n - 1, from, from - 1); from--) { }
        }

        private bool RunsOn(in PanoramaRules.View v, int l, int station, int at, int next)
        {
            float2 far = GeoS(l, at), step = GeoS(l, next) - far;
            return InFrame(v, far) && math.dot(math.normalizesafe(far - GeoS(l, station)), math.normalizesafe(step)) > 0.35f;
        }

        private static float2 LineUnits(in PanoramaState st, float2 s) =>
            st.Print != 0 ? s / new float2(st.V.Width, st.V.Height) * TrailMapRules.MapUnits : (float2)MapUnits(st.V, s);

        /// <summary>The overlay the hub places its text on (one job after the march; the lines themselves are baked): every trail's spine
        /// and every lift's support tops as map-unit points (0 .. MapUnits over the image) with visible / open-snow flags (OvLines records:
        /// kind, index, count, then count x (x, y, flags)), and the summit and base elevation points (OvSpots: kind, x, y, m, visible;
        /// the summit is the highest ground the frame shows inside the resort's depth, the base the bottom station where most lifts meet,
        /// as Labels.Svg).</summary>
        public void Overlay(in PanoramaState st)
        {
            OvLines.Clear();
            OvSpots.Clear();
            OvPlaces.Clear();
            if (st.Ok == 0)
                return;
            PanoramaRules.View v = st.V;
            int w = v.Width, h = v.Height;
            for (int t = 0; t < Trails.Count; t++)
            {
                PanoTrail tr = Trails.Get(t);
                if (tr.Pale != 0)
                    continue;
                bool loop = tr.Loop != 0;
                int n = tr.Count, segs = loop ? n : n - 1;
                float total = 0f;
                for (int i = 0; i < segs; i++)
                    total += math.distance(Pts.Get(tr.First + i), Pts.Get(tr.First + (i + 1) % n));
                float step = math.max(PanoramaPasses.OverlayStepM, total / PanoramaPasses.OverlayMaxPts);
                int head = OvLines.Count;
                OvLines.Add(PanoramaPasses.LineTrail);
                OvLines.Add(t);
                OvLines.Add(0f);
                int count = 0;
                for (int i = 0; i < segs; i++)
                {
                    float2 a = Pts.Get(tr.First + i), b = Pts.Get(tr.First + (i + 1) % n);
                    int k = math.max(1, (int)math.ceil(math.distance(a, b) / step));
                    for (int j = 0; j < k || (i == segs - 1 && j == k); j++)
                    {
                        float2 q = math.lerp(a, b, j / (float)k);
                        float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, q.x, q.y, F.Height(q.x, q.y) + 0.5f);
                        bool vis = PointVisible(v, s);
                        bool open = vis && CoverAt(st, q.x, q.y) < 0.3f;
                        float2 m = LineUnits(st, s.xy);
                        OvLines.Add(m.x);
                        OvLines.Add(m.y);
                        OvLines.Add((vis ? PanoramaPasses.FlagVisible : 0) | (open ? PanoramaPasses.FlagOpen : 0));
                        count++;
                    }
                }
                OvLines.Set(head + 2, count);
            }
            LiftGeometry(st);
            for (int l = 0; l < Lifts.Count; l++)
            {
                int n = GeoCount(l);
                if (Lifts.Get(l).Shows == PanoramaParts.LiftPale)
                    continue;
                int from = 0, to = n;
                if (st.Print != 0)
                    PrintedStretch(st, l, ref from, ref to);
                OvLines.Add(PanoramaPasses.LineLift);
                OvLines.Add(l);
                OvLines.Add(to - from);
                for (int i = from; i < to; i++)
                {
                    float2 m = LineUnits(st, GeoS(l, i));
                    OvLines.Add(m.x);
                    OvLines.Add(m.y);
                    // a printed lift is hidden only where the rope itself is: a dip in front of the tower's foot does not break the line
                    bool shown = st.Print != 0 ? RopeShown(v, l, i) : GeoVis(l, i) && InFrame(v, GeoS(l, i));
                    OvLines.Add((shown ? PanoramaPasses.FlagVisible : 0) | (i == from && from > 0 || i == to - 1 && to < n ? PanoramaPasses.FlagCut : 0));
                }
            }
            OverlayRoads(st);
            OverlayBoxes(st);
            OverlayPlaces(st);
            if (st.AreaGiven != 0)
            {
                // the hub's one definition of summit and base (its Mountain values): the spot sits where the value is measured
                if (st.AreaSummit.w > 0f)
                {
                    float3 ss = PanoramaRules.Project(ref FTab, ref CTab, v, st.AreaSummit.x, st.AreaSummit.y, F.Height(st.AreaSummit.x, st.AreaSummit.y));
                    AddSpot(v, PanoramaPasses.SpotSummit, ss, st.AreaSummit.z, PointVisible(v, ss));
                }
                if (st.AreaBase.w > 0f)
                {
                    float3 sb = PanoramaRules.Project(ref FTab, ref CTab, v, st.AreaBase.x, st.AreaBase.y, F.Height(st.AreaBase.x, st.AreaBase.y));
                    AddSpot(v, PanoramaPasses.SpotBase, sb, st.AreaBase.z, PointVisible(v, sb));
                }
                // the lowest trail point's quiet height (only when it lies 100 ft or more below the base) and up to two secondary peaks;
                // a hidden one is written with the visible flag off (the poster and the panel skip it)
                if (st.AreaPeakA.w > 0f)
                {
                    float3 sp = PanoramaRules.Project(ref FTab, ref CTab, v, st.AreaPeakA.x, st.AreaPeakA.y, F.Height(st.AreaPeakA.x, st.AreaPeakA.y));
                    AddSpot(v, PanoramaPasses.SpotPeak, sp, st.AreaPeakA.z, PointVisible(v, sp));
                }
                if (st.AreaPeakB.w > 0f)
                {
                    float3 sp = PanoramaRules.Project(ref FTab, ref CTab, v, st.AreaPeakB.x, st.AreaPeakB.y, F.Height(st.AreaPeakB.x, st.AreaPeakB.y));
                    AddSpot(v, PanoramaPasses.SpotPeak, sp, st.AreaPeakB.z, PointVisible(v, sp));
                }
                if (st.AreaLow.w > 0f)
                {
                    float3 sl = PanoramaRules.Project(ref FTab, ref CTab, v, st.AreaLow.x, st.AreaLow.y, F.Height(st.AreaLow.x, st.AreaLow.y));
                    AddSpot(v, PanoramaPasses.SpotLow, sl, st.AreaLow.z, PointVisible(v, sl));
                }
                return;
            }
            // the summit: the highest ground the frame shows inside the resort's depth
            float beyond = v.DB + PanoramaRules.KeepM, best = float.MinValue;
            float2 at = default;
            for (int i = 0; i < w * h; i += 3)
            {
                float d = Depth.Get(i);
                if (PanoramaRules.IsSky(d) || d > beyond || Wh.Get(i) <= best)
                    continue;
                best = Wh.Get(i);
                at = new float2(Wx.Get(i), Wz.Get(i));
            }
            if (best > float.MinValue)
                AddSpot(v, PanoramaPasses.SpotSummit, PanoramaRules.Project(ref FTab, ref CTab, v, at.x, at.y, best), best, true);
            // the base: the bottom station with the most other bottom stations within 200 m (ties: the lowest)
            float baseH = float.MaxValue;
            float2 baseAt = default;
            int bestN = -1;
            for (int a = 0; a < Stations.Count; a++)
            {
                PanoStation sa = Stations.Get(a);
                if (sa.Top != 0)
                    continue;
                int nn = 0;
                for (int b = 0; b < Stations.Count; b++)
                    if (Stations.Get(b).Top == 0 && math.distance(Stations.Get(b).P, sa.P) < 200f)
                        nn++;
                float hh = F.Height(sa.P.x, sa.P.y);
                if (nn > bestN || (nn == bestN && hh < baseH))
                {
                    bestN = nn;
                    baseH = hh;
                    baseAt = sa.P;
                }
            }
            if (baseH < float.MaxValue)
            {
                float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, baseAt.x, baseAt.y, baseH);
                AddSpot(v, PanoramaPasses.SpotBase, s, baseH, PointVisible(v, s));
            }
        }

        /// <summary>The scene's hidden set from the overlay just written (Overlay; the same samples the labels read). A trail's
        /// visible share is its visible samples over its samples (the samples sit every OverlayStepM along it); the hidden share is the hidden
        /// trail length over the whole. The scene has a back side (st.Back) when the hidden share is over BackHiddenShare, or BackLowCount
        /// trails or more show under BackLowShare. The back set: the trails under BackSetShare visible that fall away from the
        /// view (FallsAway: a trail hidden in its own gully on the face the view shows stays out, the main view names it), the lifts whose line
        /// the view hides over half of or whose base station it hides, and the lift whose top is nearest each back trail's top (its way up).
        /// The inset's arrow starts at the top station of a back lift the view shows (the shared top), else at the summit spot, else none (-1).</summary>
        public void HiddenSet(ref PanoramaState st)
        {
            OvHidden.Clear();
            st.Back = 0;
            st.HiddenShare = 0f;
            st.LowTrails = 0;
            if (st.Ok == 0)
                return;
            PanoramaRules.View v = st.V;
            int nt = Trails.Count, nl = Lifts.Count;
            for (int k = 0; k < PanoramaPasses.HiddenHead; k++)
                OvHidden.Add(0f);
            OvHidden.Set(5, nt);
            OvHidden.Set(6, nl);
            for (int k = 0; k < nt + nl; k++)
                OvHidden.Add(0f);
            float hidden = 0f, total = 0f;
            int low = 0, i = 0;
            while (i + 2 < OvLines.Count)
            {
                int kind = (int)OvLines.Get(i), idx = (int)OvLines.Get(i + 1), n = (int)OvLines.Get(i + 2);
                int vis = 0;
                for (int j = 0; j < n; j++)
                    if (((int)OvLines.Get(i + 3 + 3 * j + 2) & PanoramaPasses.FlagVisible) != 0)
                        vis++;
                float share = n > 0 ? vis / (float)n : 0f;
                if (kind == PanoramaPasses.LineTrail && idx >= 0 && idx < nt)
                {
                    PanoTrail tr = Trails.Get(idx);
                    int segs = tr.Loop != 0 ? tr.Count : tr.Count - 1;
                    float len = 0f;
                    for (int s = 0; s < segs; s++)
                        len += math.distance(Pts.Get(tr.First + s), Pts.Get(tr.First + (s + 1) % tr.Count));
                    total += len;
                    hidden += len * (1f - share);
                    if (share < PanoramaPasses.BackLowShare)
                        low++;
                    OvHidden.Set(PanoramaPasses.HiddenHead + idx, FallsAway(v, tr) ? share : PanoramaPasses.TrailFacing + share);
                }
                else if (kind == PanoramaPasses.LineLift && idx >= 0 && idx < nl)
                {
                    PanoLift lift = Lifts.Get(idx);
                    float2 dir = math.normalizesafe(lift.Top - lift.Base);
                    float2 bp = lift.Base - dir * PanoramaPasses.StationOffsetM;
                    float3 bs = PanoramaRules.Project(ref FTab, ref CTab, v, bp.x, bp.y, F.Height(bp.x, bp.y) + 6f);
                    if (share < 0.5f || !PointVisible(v, bs))
                        OvHidden.Set(PanoramaPasses.HiddenHead + nt + idx, PanoramaPasses.LiftHiddenFlag);
                }
                i += 3 + 3 * n;
            }
            // Each back trail's way up, the lift whose top is nearest the trail's top
            for (int t = 0; t < nt && nl > 0; t++)
            {
                if (OvHidden.Get(PanoramaPasses.HiddenHead + t) >= PanoramaPasses.BackSetShare || Trails.Get(t).Pale != 0)
                    continue;
                float2 top = TopOf(Trails.Get(t));
                int bestL = -1;
                float bestD = float.MaxValue;
                for (int l = 0; l < nl; l++)
                {
                    float d = math.distancesq(Lifts.Get(l).Top, top);
                    if (d < bestD)
                    {
                        bestD = d;
                        bestL = l;
                    }
                }
                if (bestL >= 0 && OvHidden.Get(PanoramaPasses.HiddenHead + nt + bestL) < 0.5f)
                    OvHidden.Set(PanoramaPasses.HiddenHead + nt + bestL, PanoramaPasses.LiftServesFlag);
            }
            st.HiddenShare = total > 0f ? hidden / total : 0f;
            st.LowTrails = low;
            st.Back = st.HiddenShare > PanoramaPasses.BackHiddenShare || low >= PanoramaPasses.BackLowCount ? 1 : 0;
            // the arrow: the top station of a back lift the view shows (a hidden lift's first, then a serving one's), else the summit
            float2 arrow = new float2(-1f);
            for (int pass = 0; pass < 2 && arrow.x < 0f; pass++)
                for (int l = 0; l < nl && arrow.x < 0f; l++)
                {
                    float f = OvHidden.Get(PanoramaPasses.HiddenHead + nt + l);
                    if (pass == 0 ? f < 0.9f : f < 0.5f || f > 0.9f)
                        continue;
                    PanoLift lift = Lifts.Get(l);
                    float2 tp = lift.Top + math.normalizesafe(lift.Top - lift.Base) * PanoramaPasses.StationOffsetM;
                    float3 ts = PanoramaRules.Project(ref FTab, ref CTab, v, tp.x, tp.y, F.Height(tp.x, tp.y) + 6f);
                    if (PointVisible(v, ts))
                    {
                        int2 m = MapUnits(v, ts.xy);
                        arrow = new float2(m.x, m.y);
                    }
                }
            if (arrow.x < 0f)
                for (int s = 0; s + 4 < OvSpots.Count; s += 5)
                    if ((int)OvSpots.Get(s) == PanoramaPasses.SpotSummit && OvSpots.Get(s + 4) > 0.5f)
                    {
                        arrow = new float2(OvSpots.Get(s + 1), OvSpots.Get(s + 2));
                        break;
                    }
            OvHidden.Set(0, st.Back);
            OvHidden.Set(1, st.HiddenShare);
            OvHidden.Set(2, low);
            OvHidden.Set(3, arrow.x);
            OvHidden.Set(4, arrow.y);
        }

        /// <summary>Does the trail fall away from the view (its low end farther along the view's heading than its high
        /// end)? A trail on the face the view looks at falls toward the viewer.</summary>
        private bool FallsAway(in PanoramaRules.View v, PanoTrail tr)
        {
            float2 a = Pts.Get(tr.First), b = Pts.Get(tr.First + tr.Count - 1);
            float ha = F.Height(a.x, a.y), hb = F.Height(b.x, b.y);
            float2 top = ha >= hb ? a : b, bottom = ha >= hb ? b : a;
            return math.dot(bottom - top, v.Fwd) > 0f;
        }

        /// <summary>The trail's top: its higher end (a loop's first point).</summary>
        private float2 TopOf(PanoTrail tr)
        {
            float2 a = Pts.Get(tr.First), b = Pts.Get(tr.First + tr.Count - 1);
            return tr.Loop != 0 || F.Height(a.x, a.y) >= F.Height(b.x, b.y) ? a : b;
        }

        /// <summary>Every named road (PanoramaRoads.Named) as a LineRoad record: its plan points resampled every OverlayStepM (at most
        /// RoadOverlayMaxPts, longer roads step wider), visible where the painting shows the road at a fade of RoadLabelFade or more;
        /// round: open (FlagOpen) where it is visible and the forest cover there is under 0.3, as a trail point.</summary>
        private void OverlayRoads(in PanoramaState st)
        {
            PanoramaRules.View v = st.V;
            for (int at = 0; at + PanoramaRoads.Head <= RoadPts.Count; at = PanoramaRoads.Next(ref RoadPts, at))
            {
                int n = (int)RoadPts.Get(at), kind = (int)RoadPts.Get(at + 2), name = (int)RoadPts.Get(at + 3);
                if (!PanoramaRoads.Named(kind, name) || n < 2)
                    continue;
                float total = 0f;
                for (int i = 1; i < n; i++)
                    total += math.distance(PanoramaRoads.PlanPt(ref RoadPts, at, i - 1), PanoramaRoads.PlanPt(ref RoadPts, at, i));
                float step = math.max(PanoramaPasses.OverlayStepM, total / PanoramaPasses.RoadOverlayMaxPts);
                int head = OvLines.Count;
                OvLines.Add(PanoramaPasses.LineRoad);
                OvLines.Add(PanoramaRoads.LineIndex(name, kind));
                OvLines.Add(0f);
                int count = 0;
                float next = 0f, acc = 0f;
                for (int i = 0; i < n; i++)
                {
                    float2 q = PanoramaRoads.PlanPt(ref RoadPts, at, i);
                    if (i > 0)
                        acc += math.distance(PanoramaRoads.PlanPt(ref RoadPts, at, i - 1), q);
                    if (i > 0 && i < n - 1 && acc < next)
                        continue;
                    next = acc + step;
                    float y = RoadPts.Get(at + PanoramaRoads.Head + 3 * i + 1), g = F.Height(q.x, q.y);
                    float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, q.x, q.y, math.max(y, g) + 0.3f);
                    bool vis = y > g - PanoramaPasses.RoadTunnelM && PointVisible(v, s) && FadeAt(q) >= PanoramaPasses.RoadLabelFade;
                    bool open = vis && CoverAt(st, q.x, q.y) < 0.3f;   // a tag needs a clear run (PanoramaRoads.ClearRun)
                    int2 m = MapUnits(v, s.xy);
                    OvLines.Add(m.x);
                    OvLines.Add(m.y);
                    OvLines.Add((vis ? PanoramaPasses.FlagVisible : 0) | (open ? PanoramaPasses.FlagOpen : 0));
                    count++;
                }
                OvLines.Set(head + 2, count);
            }
        }

        /// <summary>The fade of a road point (PanoramaRoads.FadeK from the nearest lift base or lodge).</summary>
        private float FadeAt(float2 q)
        {
            float best = float.MaxValue;
            for (int i = 0; i < Lifts.Count; i++)
                best = math.min(best, math.distancesq(Lifts.Get(i).Base, q));
            for (int i = 0; i < Buildings.Count; i++)
                if (Buildings.Get(i).Lodge != 0)
                    best = math.min(best, math.distancesq(new float2(Buildings.Get(i).X, Buildings.Get(i).Z), q));
            return PanoramaRoads.FadeK(best < float.MaxValue ? math.sqrt(best) : 1e9f);
        }

        /// <summary>The painted buildings near the resort as LineBox records (the screen box of the exaggerated footprint and roof, four
        /// corners, visible when the footprint's center shows): a callout keeps off them when it can.</summary>
        private void OverlayBoxes(in PanoramaState st)
        {
            PanoramaRules.View v = st.V;
            int boxes = 0;
            for (int bi = 0; bi < Buildings.Count && boxes < PanoramaPasses.BoxMax && bi < BuildingK.Count; bi++)
            {
                PanoBuilding b = Buildings.Get(bi);
                float kx = BuildingK.Get(bi);
                float a = math.radians(b.AngleDeg);
                float2 bp = new float2(b.X, b.Z);
                if (FadeAt(bp) < 1f)
                    continue;   // only the buildings near the resort (within PanoramaRoads.FadeNearM of a lift base or a lodge)
                float2 ax = new float2(math.cos(a), -math.sin(a)) * (b.W * kx * 0.5f), az = new float2(math.sin(a), math.cos(a)) * (b.D * kx * 0.5f);
                float hp = b.H * kx * PanoramaRules.HeightShareOfScale + math.min(b.W, b.D) * kx * 0.42f;
                float g = F.Height(b.X, b.Z);
                float3 c = PanoramaRules.Project(ref FTab, ref CTab, v, b.X, b.Z, g + 1f);
                if (!PointVisible(v, c))
                    continue;
                float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
                for (int k = 0; k < 8; k++)
                {
                    float2 p = bp + ((k & 1) != 0 ? ax : -ax) + ((k & 2) != 0 ? az : -az);
                    float3 s = PanoramaRules.Project(ref FTab, ref CTab, v, p.x, p.y, F.Height(p.x, p.y) + ((k & 4) != 0 ? hp : 0f));
                    lo = math.min(lo, s.xy);
                    hi = math.max(hi, s.xy);
                }
                if (hi.x < 0f || hi.y < 0f || lo.x > v.Width || lo.y > v.Height)
                    continue;
                int2 m0 = MapUnits(v, lo), m1 = MapUnits(v, hi);
                OvLines.Add(PanoramaPasses.LineBox);
                OvLines.Add(bi);
                OvLines.Add(4);
                OvLines.Add(m0.x); OvLines.Add(m0.y); OvLines.Add(PanoramaPasses.FlagVisible);
                OvLines.Add(m1.x); OvLines.Add(m0.y); OvLines.Add(PanoramaPasses.FlagVisible);
                OvLines.Add(m1.x); OvLines.Add(m1.y); OvLines.Add(PanoramaPasses.FlagVisible);
                OvLines.Add(m0.x); OvLines.Add(m1.y); OvLines.Add(PanoramaPasses.FlagVisible);
                boxes++;
            }
            // each painted lot as a LineBox too (index -1 - its place's record number): badges and names keep off it, its
            // own P / P$ badge sits on it (PosterPaint.PlaceBadges, trailMapRules placeBadges)
            float kl = (1f + v.Width / 1024f) * 0.5f;
            for (int i = 0; i + PanoramaPlaces.PlaceStride <= Places.Count; i += PanoramaPlaces.PlaceStride)
            {
                if (!LotPainted(i, v, kl, out PanoramaRoads.Lot lot, out _))
                    continue;
                float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue), n = new float2(-lot.U.y, lot.U.x);
                for (int k = 0; k < 4; k++)
                {
                    float2 p = lot.C + lot.U * ((k & 1) != 0 ? lot.HalfL : -lot.HalfL) + n * ((k & 2) != 0 ? lot.HalfW : -lot.HalfW);
                    float3 sp = PanoramaRules.Project(ref FTab, ref CTab, v, p.x, p.y, F.Height(p.x, p.y));
                    lo = math.min(lo, sp.xy);
                    hi = math.max(hi, sp.xy);
                }
                int2 m0 = MapUnits(v, lo), m1 = MapUnits(v, hi);
                OvLines.Add(PanoramaPasses.LineBox);
                OvLines.Add(PanoramaPasses.LotBoxIndex(i / PanoramaPlaces.PlaceStride));
                OvLines.Add(4);
                OvLines.Add(m0.x); OvLines.Add(m0.y); OvLines.Add(PanoramaPasses.FlagVisible);
                OvLines.Add(m1.x); OvLines.Add(m0.y); OvLines.Add(PanoramaPasses.FlagVisible);
                OvLines.Add(m1.x); OvLines.Add(m1.y); OvLines.Add(PanoramaPasses.FlagVisible);
                OvLines.Add(m0.x); OvLines.Add(m1.y); OvLines.Add(PanoramaPasses.FlagVisible);
            }
        }

        /// <summary>One overlay record per world place (PanoramaPlaces.OvStride: kind, x, y, facts, spaces, visible, baseDistM). A building's
        /// anchor is the roof of its painted box (the painted building within PlaceMatchM, with the painting's exaggeration as OverlayBoxes),
        /// else its height above the ground; a stop or a lot is its ground point. Visible when the roof or the ground point shows.</summary>
        private void OverlayPlaces(in PanoramaState st)
        {
            PanoramaRules.View v = st.V;
            int n = Places.Count / PanoramaPlaces.PlaceStride;
            for (int i = 0; i < n; i++)
            {
                int at = i * PanoramaPlaces.PlaceStride;
                float2 p = new float2(Places.Get(at + 1), Places.Get(at + 2));
                float hM = Places.Get(at + 5), g = F.Height(p.x, p.y), lift = hM > 0f ? hM : 0.5f;
                if (hM > 0f)
                {
                    int best = -1;
                    float bestD = PanoramaPlaces.PlaceMatchM * PanoramaPlaces.PlaceMatchM;
                    for (int bi = 0; bi < Buildings.Count && bi < BuildingK.Count; bi++)
                    {
                        PanoBuilding b = Buildings.Get(bi);
                        float d = math.distancesq(new float2(b.X, b.Z), p);
                        if (d <= bestD)
                        {
                            bestD = d;
                            best = bi;
                        }
                    }
                    if (best >= 0)
                    {
                        PanoBuilding b = Buildings.Get(best);
                        float kx = BuildingK.Get(best);
                        lift = b.H * kx * PanoramaRules.HeightShareOfScale + math.min(b.W, b.D) * kx * 0.42f;
                    }
                }
                float3 roof = PanoramaRules.Project(ref FTab, ref CTab, v, p.x, p.y, g + lift);
                bool vis = PointVisible(v, roof) || PointVisible(v, PanoramaRules.Project(ref FTab, ref CTab, v, p.x, p.y, g + 1f));
                // a painted lot's anchor is its patch's center, so its P / P$ badge sits on the patch
                if (LotPainted(at, v, (1f + v.Width / 1024f) * 0.5f, out PanoramaRoads.Lot lot, out _))
                {
                    roof = PanoramaRules.Project(ref FTab, ref CTab, v, lot.C.x, lot.C.y, F.Height(lot.C.x, lot.C.y));
                    vis = true;
                }
                int2 u = MapUnits(v, roof.xy);
                OvPlaces.Add(Places.Get(at));
                OvPlaces.Add(u.x);
                OvPlaces.Add(u.y);
                OvPlaces.Add(Places.Get(at + 3));
                OvPlaces.Add(Places.Get(at + 4));
                OvPlaces.Add(vis ? 1f : 0f);
                OvPlaces.Add(st.AreaBase.w > 0f ? math.distance(p, st.AreaBase.xy) : -1f);
            }
        }

        private void AddSpot(in PanoramaRules.View v, int kind, float3 s, float m, bool vis)
        {
            int2 u = MapUnits(v, s.xy);
            OvSpots.Add(kind);
            OvSpots.Add(u.x);
            OvSpots.Add(u.y);
            OvSpots.Add(m);
            OvSpots.Add(vis ? 1f : 0f);
        }
    }
}
