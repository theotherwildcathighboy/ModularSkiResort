// The panorama renderer for the test host: the orchestration a P1 PanoramaSystem will do with Burst jobs, here on float[] over ONE
// thread (the slow upper bound). Every per-pixel / per-cell / per-stroke rule is PanoramaRules; this file owns the loops, the buffers,
// the scene preparation (tree suppression in trail swaths, trail raster, forest cover) and the framing / azimuth search.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal struct FloatBuf : TrailMapRules.IFloatGrid
    {
        public float[] A;
        public float Get(int i) => A[i];
        public void Set(int i, float v) => A[i] = v;
    }

    internal struct ColorBuf : PanoramaRules.IColorBuffer
    {
        public float[] A;
        public float3 Get(int i) => new float3(A[3 * i], A[3 * i + 1], A[3 * i + 2]);
        public void Set(int i, float3 c)
        {
            A[3 * i] = c.x;
            A[3 * i + 1] = c.y;
            A[3 * i + 2] = c.z;
        }
    }

    /// <summary>A content point: where the resort is (framing, visibility). Trail spine samples carry their trail and the length they stand for.</summary>
    internal struct ContentPt
    {
        public float2 P;
        public float H;       // height above the ground to frame (lift rope, roof)
        public int Trail;     // -1 = not a trail spine sample
        public float LenM;    // spine length this sample stands for
        public bool Edge;     // a swath edge sample (framing only)
    }

    internal struct Station
    {
        public float2 P;
        public float AngDeg;
        public int Lift;
        public bool Top;
    }

    /// <summary>The scene prepared once (independent of the view).</summary>
    internal sealed class Prepared
    {
        public Scene S;
        public Field F;
        public float HLo, HHi;
        public float2 ContentMin, ContentMax;
        public readonly List<ContentPt> Content = new List<ContentPt>();
        public float[] TrailLenM;
        public readonly List<TreeRow> Trees = new List<TreeRow>();
        public int TreesSuppressed;
        public readonly List<Station> Stations = new List<Station>();
        public readonly List<float2[]> Towers = new List<float2[]>();
        // trail raster (world): soft coverage of groomed / natural / bowl snow, the trail id (hover, tests)
        public float RMinX, RMinZ, RCell;
        public int RCols, RRows;
        public float[] RGroomed, RNatural, RBowl;
        public short[] RId;
        // forest cover over the main grid (TrailMapRules.ForestShares)
        public float CMinX, CMinZ, CCell;
        public int CCells;
        public float[] Cover;

        public const float RasterCellM = 2f;
        public const float StationOffsetM = 9f;

        public static Prepared Of(Scene s)
        {
            var p = new Prepared { S = s, F = s.Field() };
            p.Build();
            return p;
        }

        private void Build()
        {
            // content: trail spines every 5 m (with their edges), loops (outline + inside), lift ends and ropes, buildings
            TrailLenM = new float[S.Trails.Count];
            float lo = float.MaxValue, hi = float.MinValue;
            float2 cmin = new float2(float.MaxValue), cmax = new float2(float.MinValue);
            void Add(ContentPt c)
            {
                Content.Add(c);
                cmin = math.min(cmin, c.P);
                cmax = math.max(cmax, c.P);
                float h = F.Height(c.P.x, c.P.y);
                lo = math.min(lo, h);
                hi = math.max(hi, h);
            }
            for (int t = 0; t < S.Trails.Count; t++)
            {
                TrailIn tr = S.Trails[t];
                int n = tr.Pts.Length;
                int segs = tr.Loop ? n : n - 1;
                for (int i = 0; i < segs; i++)
                {
                    float2 a = tr.Pts[i], b = tr.Pts[(i + 1) % n];
                    float len = math.distance(a, b);
                    int k = math.max(1, (int)math.ceil(len / 5f));
                    float2 dir = math.normalizesafe(b - a), side = new float2(-dir.y, dir.x) * math.max(tr.WidthM, 8f) * 0.5f;
                    for (int j = 0; j < k; j++)
                    {
                        float2 q = math.lerp(a, b, (j + 0.5f) / k);
                        Add(new ContentPt { P = q, Trail = tr.Loop ? -1 : t, LenM = tr.Loop ? 0f : len / k });
                        if (!tr.Loop)
                        {
                            TrailLenM[t] += len / k;
                            Add(new ContentPt { P = q + side, Trail = -1, Edge = true });
                            Add(new ContentPt { P = q - side, Trail = -1, Edge = true });
                        }
                    }
                }
            }
            for (int l = 0; l < S.Lifts.Count; l++)
            {
                LiftIn lift = S.Lifts[l];
                float2 dir = math.normalizesafe(lift.Top - lift.Base);
                float ang = math.degrees(math.atan2(-dir.y, dir.x));
                Stations.Add(new Station { P = lift.Base - dir * StationOffsetM, AngDeg = ang, Lift = l, Top = false });
                Stations.Add(new Station { P = lift.Top + dir * StationOffsetM, AngDeg = ang, Lift = l, Top = true });
                Add(new ContentPt { P = lift.Base - dir * StationOffsetM, H = 14f, Trail = -1 });
                Add(new ContentPt { P = lift.Top + dir * StationOffsetM, H = 14f, Trail = -1 });
                float len = math.distance(lift.Base, lift.Top);
                if (lift.Towers == null)
                {
                    int nt = math.max(1, (int)math.round(len / 115f));
                    var tw = new float2[nt + 1];
                    for (int i = 0; i <= nt; i++)
                        tw[i] = math.lerp(lift.Base + dir * 14f, lift.Top - dir * 14f, i / (float)nt);
                    Towers.Add(tw);
                }
                else
                    Towers.Add(lift.Towers);
            }
            foreach (BuildingIn b in S.Buildings)
                Add(new ContentPt { P = new float2(b.X, b.Z), H = b.H * 1.5f + 6f, Trail = -1 });
            HLo = lo;
            HHi = math.max(hi, lo + 100f);
            ContentMin = cmin;
            ContentMax = cmax;
            BuildRaster();
            SuppressTrees();
            BuildCover();
        }

        private void BuildRaster()
        {
            float pad = 160f;
            RCell = RasterCellM;
            RMinX = ContentMin.x - pad;
            RMinZ = ContentMin.y - pad;
            RCols = (int)math.ceil((ContentMax.x - ContentMin.x + 2f * pad) / RCell) + 1;
            RRows = (int)math.ceil((ContentMax.y - ContentMin.y + 2f * pad) / RCell) + 1;
            int n = RCols * RRows;
            RGroomed = new float[n];
            RNatural = new float[n];
            RBowl = new float[n];
            RId = new short[n];
            for (int i = 0; i < n; i++)
                RId[i] = -1;
            const float soft = 4f;
            for (int t = 0; t < S.Trails.Count; t++)
            {
                TrailIn tr = S.Trails[t];
                float[] layer = tr.Kind == PanoramaRules.KindBowl ? RBowl : tr.Kind == PanoramaRules.KindNatural || tr.Kind == PanoramaRules.KindGlade ? RNatural : RGroomed;
                float strength = tr.Kind == PanoramaRules.KindGlade ? 0.6f : 1f;
                float2 bmin = new float2(float.MaxValue), bmax = new float2(float.MinValue);
                foreach (float2 q in tr.Pts)
                {
                    bmin = math.min(bmin, q);
                    bmax = math.max(bmax, q);
                }
                float half = tr.Loop ? 0f : math.max(tr.WidthM, 8f) * 0.5f;
                bmin -= half + soft * 2f;
                bmax += half + soft * 2f;
                int c0 = math.max(0, (int)((bmin.x - RMinX) / RCell)), c1 = math.min(RCols - 1, (int)((bmax.x - RMinX) / RCell) + 1);
                int r0 = math.max(0, (int)((bmin.y - RMinZ) / RCell)), r1 = math.min(RRows - 1, (int)((bmax.y - RMinZ) / RCell) + 1);
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        float2 p = new float2(RMinX + c * RCell, RMinZ + r * RCell);
                        float cov;
                        if (tr.Loop)
                        {
                            float d = Dist(p, tr.Pts, true);
                            bool inside = Fixture.InPolygon(p, tr.Pts);
                            cov = math.saturate((inside ? d : -d) / soft + 0.5f);
                        }
                        else
                        {
                            float wob = (PanoramaRules.Noise(p.x / 25f, p.y / 25f, 31u) - 0.5f) * 0.12f * half;
                            cov = math.saturate((half + wob - Dist(p, tr.Pts, false)) / soft + 0.5f);
                        }
                        cov *= strength;
                        int i = r * RCols + c;
                        if (cov > layer[i])
                            layer[i] = cov;
                        if (cov > 0.5f && RId[i] < 0)
                            RId[i] = (short)t;
                    }
            }
        }

        public static float Dist(float2 p, float2[] pts, bool loop)
        {
            float best = float.MaxValue;
            int n = pts.Length;
            for (int i = 0; i + 1 < n; i++)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, pts[i], pts[i + 1]));
            if (loop && n > 2)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, pts[n - 1], pts[0]));
            return best;
        }

        /// <summary>Raster lookup (nearest cell): groomed, natural, bowl coverage and the trail id.</summary>
        public void TrailAt(float x, float z, out float g, out float n, out float b, out int id)
        {
            int c = (int)math.round((x - RMinX) / RCell), r = (int)math.round((z - RMinZ) / RCell);
            if (c < 0 || r < 0 || c >= RCols || r >= RRows)
            {
                g = n = b = 0f;
                id = -1;
                return;
            }
            int i = r * RCols + c;
            g = RGroomed[i];
            n = RNatural[i];
            b = RBowl[i];
            id = RId[i];
        }

        /// <summary>The map shows trails as cut: trees inside a swath are dropped (glades and natural trails keep a share), as are trees
        /// on a lift line or a building's footprint. The game's own run clearing removes most of them already.</summary>
        private void SuppressTrees()
        {
            for (int i = 0; i < S.Trees.Count; i++)
            {
                TreeRow t = S.Trees[i];
                float2 tp = new float2(t.X, t.Z);
                float keep = 1f;
                foreach (TrailIn tr in S.Trails)
                {
                    bool inside = tr.Loop
                        ? Fixture.InPolygon(tp, tr.Pts) || Dist(tp, tr.Pts, true) < PanoramaRules.TrailClearPadM
                        : Dist(tp, tr.Pts, false) < math.max(tr.WidthM, 8f) * 0.5f * PanoramaRules.TrailClearScale + PanoramaRules.TrailClearPadM;
                    if (!inside)
                        continue;
                    float k = tr.Kind == PanoramaRules.KindBowl ? PanoramaRules.KeepBowl : tr.Kind == PanoramaRules.KindGlade ? PanoramaRules.KeepGlade
                        : tr.Kind == PanoramaRules.KindNatural ? PanoramaRules.KeepNatural : PanoramaRules.KeepGroomed;
                    keep = math.min(keep, k);
                }
                if (keep < 1f && PanoramaRules.Hash01((uint)i * 2654435761u + 17u) >= keep)
                {
                    TreesSuppressed++;
                    continue;
                }
                bool onLift = false;
                foreach (LiftIn l in S.Lifts)
                    onLift |= TrailMapRules.DistanceToSegment(new float2(t.X, t.Z), l.Base, l.Top) < 6f;
                if (onLift)
                {
                    TreesSuppressed++;
                    continue;
                }
                Trees.Add(t);
            }
        }

        private void BuildCover()
        {
            HeightGrid m = S.Main;
            float size = math.max(m.MaxX - m.MinX, m.MaxZ - m.MinZ);
            CCells = math.min(TrailMapRules.ForestCells, (int)math.ceil(size / TrailMapRules.ForestCellM));
            CCell = size / CCells;
            CMinX = m.MinX;
            CMinZ = m.MinZ;
            var counts = new FloatBuf { A = new float[CCells * CCells] };
            var shares = new FloatBuf { A = new float[CCells * CCells] };
            foreach (TreeRow t in Trees)
            {
                int cell = TrailMapRules.ForestCellOf(t.X, t.Z, new float2(CMinX, CMinZ), size, CCells);
                if (cell >= 0)
                    counts.A[cell] += t.Broadleaf ? 0.5f : 1f;   // a bare crown shades less
            }
            TrailMapRules.ForestShares(ref counts, ref shares, CCells, CCell);
            Cover = shares.A;
        }

        public float CoverAt(float x, float z)
        {
            float gx = (x - CMinX) / CCell - 0.5f, gz = (z - CMinZ) / CCell - 0.5f;
            if (gx < -0.5f || gz < -0.5f || gx > CCells - 0.5f || gz > CCells - 0.5f)
                return 0f;
            int x0 = math.clamp((int)math.floor(gx), 0, CCells - 1), z0 = math.clamp((int)math.floor(gz), 0, CCells - 1);
            int x1 = math.min(x0 + 1, CCells - 1), z1 = math.min(z0 + 1, CCells - 1);
            float tx = math.saturate(gx - x0), tz = math.saturate(gz - z0);
            float a = math.lerp(Cover[z0 * CCells + x0], Cover[z0 * CCells + x1], tx);
            float b = math.lerp(Cover[z1 * CCells + x0], Cover[z1 * CCells + x1], tx);
            return math.lerp(a, b, tz);
        }
    }

    internal sealed class ViewResult
    {
        public PanoramaRules.View V;
        public float[] FTab, CTab;
        public float[] Depth, Wx, Wz, Wh;
        public float[] Img;   // RGB floats
        public float PhiMul;
        public float VisibleShare, VisibleWeighted, ForeshortenedShare, BowlVisibleShare;
        public float[] TrailVisible;
        public readonly List<string> LiftFlags = new List<string>();
        public int HiddenLiftEnds;
        public float ContentTopShare, BackdropShare, BackdropShare90, SkyShare;
        public int TreesDrawn, Samples;
        public double MsFrame, MsMarch, MsLight, MsShade, MsStrokes, MsLifts, MsTotal;
        public float ScoreUphill;
        public float Score;
    }

    internal static class Renderer
    {
        public const float TopShare = 0.10f, BottomShare = 0.93f, SideShare = 0.035f;
        public const float BuildingScale = 1.8f, BuildingHeightScale = 1.5f;
        public const float VisTolM = 10f;

        /// <summary>The far range: at most this share of the frame height above the resort (75th percentile of the columns), and a sky
        /// margin over its highest peak.</summary>
        public const float FarBandShare = 0.22f, SkyMarginShare = 0.05f;

        // ---- framing ------------------------------------------------------------------------------------------------------------------

        private static float DMaxOf(Prepared p, PanoramaRules.View v)
        {
            HeightGrid g = p.S.Back ?? p.S.Main;
            float best = 0f;
            foreach (float2 c in new[] { new float2(g.MinX, g.MinZ), new float2(g.MaxX, g.MinZ), new float2(g.MinX, g.MaxZ), new float2(g.MaxX, g.MaxZ) })
                best = math.max(best, PanoramaRules.DepthOf(v, c.x, c.y));
            return best;
        }

        /// <summary>The view for azimuth <paramref name="az"/> in a w x h frame: content depth range, pitch fitted to the frame's aspect,
        /// the screen fit, the backdrop bend. Returns the tables in the result.</summary>
        public static ViewResult Frame(Prepared p, float az, int w, int h)
        {
            var res = new ViewResult();
            float2 center = (p.ContentMin + p.ContentMax) * 0.5f;
            float bandAspect = h * (BottomShare - TopShare) / (w * (1f - 2f * SideShare));
            float bestErr = float.MaxValue;
            foreach (float mul in new[] { 0.78f, 0.88f, 1f, 1.12f, 1.25f })
            {
                ViewResult r = FrameAt(p, az, w, h, center, mul, out float aspect);
                float err = math.abs(math.log(aspect / bandAspect)) + 0.25f * math.abs(math.log(mul));
                if (err < bestErr)
                {
                    bestErr = err;
                    res = r;
                }
            }
            return res;
        }

        private static ViewResult FrameAt(Prepared p, float az, int w, int h, float2 center, float mul, out float aspect)
        {
            float phi0 = math.clamp(PanoramaRules.PhiFrontDeg * mul, 34f, 64f), phi1 = math.clamp(PanoramaRules.PhiBackDeg * mul, 16f, 38f);
            PanoramaRules.View v = PanoramaRules.MakeView(az, center, p.HLo, phi0, phi1, PanoramaRules.PhiFarDeg);
            float dA = float.MaxValue, dB = float.MinValue;
            foreach (ContentPt c in p.Content)
            {
                float d = PanoramaRules.DepthOf(v, c.P.x, c.P.y);
                dA = math.min(dA, d);
                dB = math.max(dB, d);
            }
            v.DA = dA;
            v.DB = dB;
            v.DMin = dA - (0.30f * (dB - dA) + 200f);
            float dMax = math.max(DMaxOf(p, v), dB + 500f);
            v.TableCount = (int)math.ceil((dMax - v.DMin) / PanoramaRules.TableStepM) + 2;
            var res = new ViewResult { FTab = new float[v.TableCount], CTab = new float[v.TableCount], PhiMul = mul };
            var ft = new FloatBuf { A = res.FTab };
            var ct = new FloatBuf { A = res.CTab };
            PanoramaRules.BuildTables(v, ref ft, ref ct);
            float lMin = float.MaxValue, lMax = float.MinValue, uMin = float.MaxValue, uMax = float.MinValue;
            Field f = p.F;
            foreach (ContentPt c in p.Content)
            {
                float d = PanoramaRules.DepthOf(v, c.P.x, c.P.y), l = PanoramaRules.LateralOf(v, c.P.x, c.P.y);
                float g = f.Height(c.P.x, c.P.y);
                lMin = math.min(lMin, l);
                lMax = math.max(lMax, l);
                uMin = math.min(uMin, PanoramaRules.UpOf(ref ft, ref ct, v, d, g));
                uMax = math.max(uMax, PanoramaRules.UpOf(ref ft, ref ct, v, d, g + c.H));
            }
            // the summit behind the content: terrain within the content's lateral range up to KeepM behind it
            for (int i = 0; i <= 48; i++)
                for (int j = 0; j <= 48; j++)
                {
                    float l = math.lerp(lMin, lMax, i / 48f), d = math.lerp(dA, dB + PanoramaRules.KeepM, j / 48f);
                    float2 q = PanoramaRules.WorldOf(v, l, d);
                    uMax = math.max(uMax, PanoramaRules.UpOf(ref ft, ref ct, v, d, f.Height(q.x, q.y)));
                }
            float span = uMax - uMin;
            uMin -= 0.02f * span;
            float lPad = 0.04f * (lMax - lMin);
            aspect = (uMax - uMin) / (lMax - lMin + 2f * lPad);
            PanoramaRules.Fit(ref v, lMin - lPad, lMax + lPad, uMin, uMax, w, h, TopShare, BottomShare, SideShare);
            res.ContentTopShare = (v.RowBase - uMax * v.Scale) / h;
            // the backdrop bend: the far range stays a backdrop. Per column (64 samples): the rows the far terrain shows above the resort
            // silhouette; their 75th percentile at most FarBandShare of the height, and the highest far peak under a sky margin. Else KFar
            // (the far vertical scale) drops, by bisection.
            bool FarTooBig()
            {
                float l0 = (0f - v.ColCenter) / v.Scale, l1 = (w - v.ColCenter) / v.Scale;
                var rows = new float[65];
                float top = float.MaxValue;
                for (int i = 0; i <= 64; i++)
                {
                    float l = math.lerp(l0, l1, i / 64f);
                    float near = float.MaxValue, far = float.MaxValue;
                    for (int j = 0; j <= 48; j++)
                    {
                        float d = math.lerp(v.DMin, dB + PanoramaRules.KeepM, j / 48f);
                        float2 q = PanoramaRules.WorldOf(v, l, d);
                        near = math.min(near, v.RowBase - PanoramaRules.UpOf(ref ft, ref ct, v, d, f.Height(q.x, q.y)) * v.Scale);
                    }
                    for (int j = 1; j <= 96; j++)
                    {
                        float d = dB + PanoramaRules.KeepM + (dMax - dB - PanoramaRules.KeepM) * (j / 96f) * (j / 96f);
                        float2 q = PanoramaRules.WorldOf(v, l, d);
                        far = math.min(far, v.RowBase - PanoramaRules.UpOf(ref ft, ref ct, v, d, f.Height(q.x, q.y)) * v.Scale);
                    }
                    rows[i] = math.max(0f, math.min(near, h) - far);
                    top = math.min(top, far);
                }
                Array.Sort(rows);
                return top < SkyMarginShare * h || rows[48] > FarBandShare * h;
            }
            if (FarTooBig())
            {
                float lo = 0.05f, hi = v.K;
                for (int it = 0; it < 12; it++)
                {
                    v.KFar = (lo + hi) * 0.5f;
                    PanoramaRules.BuildTables(v, ref ft, ref ct);
                    if (FarTooBig())
                        hi = v.KFar;
                    else
                        lo = v.KFar;
                }
                v.KFar = lo;
                PanoramaRules.BuildTables(v, ref ft, ref ct);
            }
            res.V = v;
            return res;
        }

        // ---- march + visibility -------------------------------------------------------------------------------------------------------

        public static void March(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int n = v.Width * v.Height;
            r.Depth = new float[n];
            r.Wx = new float[n];
            r.Wz = new float[n];
            r.Wh = new float[n];
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            var d = new FloatBuf { A = r.Depth };
            var x = new FloatBuf { A = r.Wx };
            var z = new FloatBuf { A = r.Wz };
            var h = new FloatBuf { A = r.Wh };
            Field f = p.F;
            float dMax = v.DMin + (v.TableCount - 1) * PanoramaRules.TableStepM;
            int samples = 0;
            for (int c = 0; c < v.Width; c++)
                samples += PanoramaRules.MarchColumn(ref f, ref ft, ref ct, v, c, dMax, ref d, ref x, ref z, ref h);
            r.Samples = samples;
        }

        public static bool PointVisible(ViewResult r, float3 s)
        {
            PanoramaRules.View v = r.V;
            int c = (int)math.floor(s.x), row = (int)math.floor(s.y - 0.5f);
            if (c < 0 || c >= v.Width || row < 0 || row >= v.Height)
                return false;
            return PanoramaRules.Visible(r.Depth[row * v.Width + c], s.z, VisTolM) ||
                   (row + 1 < v.Height && PanoramaRules.Visible(r.Depth[(row + 1) * v.Width + c], s.z, VisTolM));
        }

        public static void Visibility(Prepared p, ViewResult r)
        {
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            PanoramaRules.View v = r.V;
            Field f = p.F;
            int nt = p.S.Trails.Count;
            r.TrailVisible = new float[nt];
            float vis = 0f, total = 0f, fore = 0f;
            foreach (ContentPt c in p.Content)
            {
                if (c.Trail < 0)
                    continue;
                float g = f.Height(c.P.x, c.P.y);
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, c.P.x, c.P.y, g + 0.5f);
                total += c.LenM;
                if (!PointVisible(r, s))
                    continue;
                vis += c.LenM;
                r.TrailVisible[c.Trail] += c.LenM;
                // foreshortened: the ground there faces away so much that 10 m of depth covers under 1/5 of the flat ground's rows
                float d2 = s.z + 10f;
                float2 q = PanoramaRules.WorldOf(v, PanoramaRules.LateralOf(v, c.P.x, c.P.y), d2);
                float3 s2 = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, f.Height(q.x, q.y));
                float flat = math.sin(PanoramaRules.PhiAt(v, s.z)) * 10f * v.Scale;
                if (s.y - s2.y < 0.2f * flat)
                    fore += c.LenM;
            }
            r.VisibleShare = total > 0f ? vis / total : 1f;
            r.ForeshortenedShare = vis > 0f ? fore / vis : 0f;
            float weighted = 0f;
            for (int t = 0; t < nt; t++)
                if (p.TrailLenM[t] > 0f)
                {
                    weighted += math.sqrt(p.TrailLenM[t]) * r.TrailVisible[t] / p.TrailLenM[t];
                    r.TrailVisible[t] /= p.TrailLenM[t];
                }
            r.VisibleWeighted = weighted;
            // bowls: a 12 m grid inside the loop
            int bIn = 0, bVis = 0;
            foreach (TrailIn t in p.S.Trails)
            {
                if (!t.Loop)
                    continue;
                float2 mn = new float2(float.MaxValue), mx = new float2(float.MinValue);
                foreach (float2 q in t.Pts)
                {
                    mn = math.min(mn, q);
                    mx = math.max(mx, q);
                }
                for (float z = mn.y; z <= mx.y; z += 12f)
                    for (float x = mn.x; x <= mx.x; x += 12f)
                        if (Fixture.InPolygon(new float2(x, z), t.Pts))
                        {
                            bIn++;
                            if (PointVisible(r, PanoramaRules.Project(ref ft, ref ct, v, x, z, f.Height(x, z) + 0.5f)))
                                bVis++;
                        }
            }
            r.BowlVisibleShare = bIn > 0 ? bVis / (float)bIn : 1f;
            // lift ends: the station's roof point
            r.LiftFlags.Clear();
            r.HiddenLiftEnds = 0;
            foreach (Station st in p.Stations)
            {
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, st.P.x, st.P.y, f.Height(st.P.x, st.P.y) + 6f);
                if (!PointVisible(r, s))
                {
                    r.HiddenLiftEnds++;
                    r.LiftFlags.Add($"{p.S.Lifts[st.Lift].Name} {(st.Top ? "top" : "base")} hidden");
                }
            }
            // the band above the resort: rows that show sky or terrain beyond the resort's back + KeepM (the backdrop), per column, median
            float beyond = v.DB + PanoramaRules.KeepM;
            var bands = new List<float>();
            var skies = new List<float>();
            for (int c = 0; c < v.Width; c += 4)
            {
                int rows = 0, sky = 0;
                for (int row = 0; row < v.Height; row++)
                {
                    float dd = r.Depth[row * v.Width + c];
                    if (!PanoramaRules.IsSky(dd) && dd < beyond)
                        break;
                    if (PanoramaRules.IsSky(dd))
                        sky++;
                    else
                        rows++;
                }
                bands.Add(rows / (float)v.Height);
                skies.Add(sky / (float)v.Height);
            }
            bands.Sort();
            skies.Sort();
            r.BackdropShare = bands[bands.Count / 2];
            r.BackdropShare90 = bands[bands.Count * 9 / 10];
            r.SkyShare = skies[skies.Count / 2];
        }

        public static float UphillAz(Prepared p)
        {
            float2 sum = float2.zero;
            foreach (LiftIn l in p.S.Lifts)
                sum += math.normalizesafe(l.Top - l.Base);
            if (math.lengthsq(sum) < 1e-6f)
                return 0f;
            return math.degrees(math.atan2(sum.x, sum.y));   // 0 = north (+z), 90 = east
        }

        public static List<ViewResult> ScanAzimuths(Prepared p, int w, int h, int steps)
        {
            float up = UphillAz(p);
            var list = new List<ViewResult>();
            for (int i = 0; i < steps; i++)
            {
                float az = i * 360f / steps;
                ViewResult r = Frame(p, az, w, h);
                March(p, r);
                Visibility(p, r);
                r.ScoreUphill = math.cos(math.radians(az - up));
                r.Score = PanoramaRules.AzimuthScore(r.VisibleWeighted, r.ScoreUphill, r.HiddenLiftEnds);
                r.Depth = r.Wx = r.Wz = r.Wh = null;
                list.Add(r);
            }
            return list;
        }

        // ---- full render --------------------------------------------------------------------------------------------------------------

        public static ViewResult Render(Prepared p, float az, int w, int h)
        {
            var sw = Stopwatch.StartNew();
            ViewResult r = Frame(p, az, w, h);
            r.MsFrame = sw.Elapsed.TotalMilliseconds;
            March(p, r);
            r.MsMarch = sw.Elapsed.TotalMilliseconds - r.MsFrame;
            double t0 = sw.Elapsed.TotalMilliseconds;
            LightGrid main = LightGrid.Build(p, r, true), back = LightGrid.Build(p, r, false);
            r.MsLight = sw.Elapsed.TotalMilliseconds - t0;
            t0 = sw.Elapsed.TotalMilliseconds;
            Shade(p, r, main, back);
            r.MsShade = sw.Elapsed.TotalMilliseconds - t0;
            t0 = sw.Elapsed.TotalMilliseconds;
            Strokes(p, r, main);
            r.MsStrokes = sw.Elapsed.TotalMilliseconds - t0;
            t0 = sw.Elapsed.TotalMilliseconds;
            LiftLines(p, r);
            r.MsLifts = sw.Elapsed.TotalMilliseconds - t0;
            r.MsTotal = sw.Elapsed.TotalMilliseconds;
            Visibility(p, r);
            return r;
        }

        /// <summary>The world-space light map: LightCell per cell over the main grid (only cells the frame can show) or the backdrop.</summary>
        internal sealed class LightGrid
        {
            public float MinX, MinZ, Cell;
            public int Cols, Rows;
            public float[] L;   // 4 per cell

            public static LightGrid Build(Prepared p, ViewResult r, bool main)
            {
                HeightGrid g = main ? p.S.Main : p.S.Back;
                if (g == null)
                    return null;
                PanoramaRules.View v = r.V;
                float ext = math.max(g.MaxX - g.MinX, g.MaxZ - g.MinZ);
                var lg = new LightGrid { MinX = g.MinX, MinZ = g.MinZ, Cell = main ? math.max(g.CellM, ext / 640f) : math.max(g.CellM, ext / 320f) };
                lg.Cols = (int)math.ceil((g.MaxX - g.MinX) / lg.Cell) + 1;
                lg.Rows = (int)math.ceil((g.MaxZ - g.MinZ) / lg.Cell) + 1;
                lg.L = new float[lg.Cols * lg.Rows * 4];
                Field f = p.F;
                float3 sun = PanoramaRules.SunDir(v.AzDeg);
                float span = math.max(lg.Cell, main ? 6f : 24f);
                float lMin = (0f - v.ColCenter) / v.Scale - 80f, lMax = (v.Width - v.ColCenter) / v.Scale + 80f;
                for (int rr = 0; rr < lg.Rows; rr++)
                    for (int c = 0; c < lg.Cols; c++)
                    {
                        float x = lg.MinX + c * lg.Cell, z = lg.MinZ + rr * lg.Cell;
                        float l = PanoramaRules.LateralOf(v, x, z), d = PanoramaRules.DepthOf(v, x, z);
                        if (l < lMin || l > lMax || d < v.DMin - 80f)
                            continue;
                        float4 o = PanoramaRules.LightCell(ref f, x, z, span, sun);
                        int i = (rr * lg.Cols + c) * 4;
                        lg.L[i] = o.x;
                        lg.L[i + 1] = o.y;
                        lg.L[i + 2] = o.z;
                        lg.L[i + 3] = o.w;
                    }
                return lg;
            }

            public bool Inside(float x, float z) => x >= MinX && z >= MinZ && x <= MinX + (Cols - 1) * Cell && z <= MinZ + (Rows - 1) * Cell;

            public float4 At(float x, float z)
            {
                float gx = math.clamp((x - MinX) / Cell, 0f, Cols - 1.001f), gz = math.clamp((z - MinZ) / Cell, 0f, Rows - 1.001f);
                int x0 = (int)gx, z0 = (int)gz;
                float tx = gx - x0, tz = gz - z0;
                int i00 = (z0 * Cols + x0) * 4, i10 = i00 + 4, i01 = i00 + Cols * 4, i11 = i01 + 4;
                float4 a = new float4(L[i00], L[i00 + 1], L[i00 + 2], L[i00 + 3]), b = new float4(L[i10], L[i10 + 1], L[i10 + 2], L[i10 + 3]);
                float4 c = new float4(L[i01], L[i01 + 1], L[i01 + 2], L[i01 + 3]), d = new float4(L[i11], L[i11 + 1], L[i11 + 2], L[i11 + 3]);
                return math.lerp(math.lerp(a, b, tx), math.lerp(c, d, tx), tz);
            }
        }

        public static float FogOf(PanoramaRules.View v, float d) =>
            0.05f * math.saturate((d - v.DA) / math.max(v.DB - v.DA, 1f)) + 0.66f * math.smoothstep(v.DB + PanoramaRules.KeepM, v.DB + PanoramaRules.KeepM + 2600f, d);

        public static float FarOf(PanoramaRules.View v, float d) => math.smoothstep(v.DB + PanoramaRules.KeepM, v.DB + PanoramaRules.KeepM + 900f, d);

        private static void Shade(Prepared p, ViewResult r, LightGrid main, LightGrid back)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            r.Img = new float[w * h * 3];
            var img = new ColorBuf { A = r.Img };
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            float dMax = v.DMin + (v.TableCount - 1) * PanoramaRules.TableStepM;
            // the sky: zenith at the top, pale at the far horizon line (the flat ground at the table end: it converges)
            float horizon = math.clamp(v.RowBase - PanoramaRules.UpOf(ref ft, ref ct, v, dMax, v.HRef) * v.Scale, 0.15f * h, h);
            float range = p.HHi - p.HLo;
            for (int row = 0; row < h; row++)
                for (int c = 0; c < w; c++)
                {
                    int i = row * w + c;
                    float d = r.Depth[i];
                    if (PanoramaRules.IsSky(d))
                    {
                        float cloud = math.smoothstep(0.58f, 0.9f, PanoramaRules.Noise(c / 320f + row / 900f, row / 38f, 3u) * 0.75f + PanoramaRules.Noise(c / 90f, row / 20f, 5u) * 0.25f) *
                                      math.smoothstep(0.2f, 0.75f, row / math.max(horizon, 1f)) * 0.55f;
                        img.Set(i, PanoramaRules.SkyColor(row / math.max(horizon, 1f), cloud));
                        continue;
                    }
                    float x = r.Wx[i], z = r.Wz[i], hh = r.Wh[i];
                    float4 L = main != null && main.Inside(x, z) && p.F.InMain(x, z) ? main.At(x, z) : back != null ? back.At(x, z) : new float4(0.8f, 1f, 0f, 0.5f);
                    p.TrailAt(x, z, out float g, out float nat, out float bowl, out _);
                    float far = FarOf(v, d);
                    float cover = p.CoverAt(x, z);
                    if (far > 0f)
                    {
                        // the backdrop has no tree data: forest below a tree line, in patches (a painter's shorthand)
                        float line = p.HHi + 120f + 160f * (PanoramaRules.Noise(x / 900f, z / 900f, 41u) - 0.5f);
                        float farCover = (1f - math.smoothstep(line - 80f, line + 80f, hh)) * math.smoothstep(0.35f, 0.6f, PanoramaRules.Noise(x / 380f, z / 380f, 42u));
                        cover = math.lerp(cover, farCover * 0.9f, far);
                    }
                    var s = new PanoramaRules.Surface
                    {
                        Direct = L.x,
                        Open = L.y,
                        SlopeDeg = L.z,
                        Bounce = L.w,
                        HeightShare = math.saturate((hh - p.HLo) / range),
                        Cover = cover,
                        Groomed = g,
                        Natural = nat,
                        Bowl = bowl,
                        Fog = FogOf(v, d),
                        Far = far,
                        Brush = PanoramaRules.Noise(x / 70f, z / 70f, 1u) * 0.65f + PanoramaRules.Noise(x / 23f, z / 23f, 2u) * 0.35f,
                        Fine = PanoramaRules.Noise(x / 4f, z / 7f, 4u),
                        Crag = PanoramaRules.Noise(x / 34f, z / 34f, 6u) * 0.7f + PanoramaRules.Noise(x / 11f, z / 11f, 7u) * 0.3f,
                    };
                    img.Set(i, PanoramaRules.GroundColor(s));
                }
        }

        private struct Item
        {
            public float D;
            public int Index;   // >= 0 tree, -1 - k building k, -1000 - k station k
            public float3 S;
        }

        private static void Strokes(Prepared p, ViewResult r, LightGrid light)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            var img = new ColorBuf { A = r.Img };
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            Field f = p.F;
            var items = new List<Item>(p.Trees.Count);
            for (int i = 0; i < p.Trees.Count; i++)
            {
                TreeRow t = p.Trees[i];
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, t.X, t.Z, t.Y);
                if (s.x < -20f || s.x > w + 20f || s.y < 0f || s.y > h + 30f)
                    continue;
                if (s.y <= h && !PointVisible(r, s))
                    continue;
                items.Add(new Item { D = s.z, Index = i, S = s });
            }
            for (int b = 0; b < p.S.Buildings.Count; b++)
            {
                BuildingIn bi = p.S.Buildings[b];
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, bi.X, bi.Z, f.Height(bi.X, bi.Z));
                if (PointVisible(r, s))
                    items.Add(new Item { D = s.z, Index = -1 - b, S = s });
            }
            for (int k = 0; k < p.Stations.Count; k++)
            {
                Station st = p.Stations[k];
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, st.P.x, st.P.y, f.Height(st.P.x, st.P.y));
                if (PointVisible(r, s))
                    items.Add(new Item { D = s.z, Index = -1000 - k, S = s });
            }
            // back to front, ties by index (a stable order: the same picture every build)
            items.Sort((a, b) => a.D != b.D ? b.D.CompareTo(a.D) : a.Index.CompareTo(b.Index));
            float3 sun = PanoramaRules.SunDir(v.AzDeg);
            float2 shadowDir = -math.normalizesafe(new float2(sun.x, sun.z));
            float shadowPerM = 1f / math.tan(math.radians(PanoramaRules.SunAltDeg));
            float sunSide = math.dot(new float2(sun.x, sun.z), v.Right) < 0f ? -1f : 1f;
            float range = p.HHi - p.HLo;
            // pass 1: the shadows on the snow (painted before the trees)
            foreach (Item it in items)
            {
                if (it.Index < 0)
                    continue;
                TreeRow t = p.Trees[it.Index];
                float upPerM = PanoramaRules.Tab(ref ct, v, it.D, false);
                float depth01 = math.saturate((it.D - v.DA) / math.max(v.DB - v.DA, 1f));
                float share = math.saturate((t.Y - p.HLo) / range);
                float hp = PanoramaRules.TreePx(t.HeightM, upPerM, v.Scale, depth01, share);
                float trueM = hp / math.max(upPerM * v.Scale, 1e-3f);   // the stroke's height in world m
                float2 tip = new float2(t.X, t.Z) + shadowDir * trueM * shadowPerM * 0.55f;
                float3 st = PanoramaRules.Project(ref ft, ref ct, v, tip.x, tip.y, f.Height(tip.x, tip.y));
                float fog = FogOf(v, it.D);
                PanoramaRules.PaintTreeShadow(ref img, w, h, it.S.x, it.S.y, st.x, st.y, math.max(hp * (t.Broadleaf ? 0.55f : 0.45f), 3f), (t.Broadleaf ? 0.45f : 0.85f) * (1f - fog));
            }
            // pass 2: trees and buildings, back to front
            int drawn = 0;
            foreach (Item it in items)
            {
                float fog = FogOf(v, it.D);
                if (it.Index >= 0)
                {
                    TreeRow t = p.Trees[it.Index];
                    float upPerM = PanoramaRules.Tab(ref ct, v, it.D, false);
                    float depth01 = math.saturate((it.D - v.DA) / math.max(v.DB - v.DA, 1f));
                    float share = math.saturate((t.Y - p.HLo) / range);
                    float hp = PanoramaRules.TreePx(t.HeightM, upPerM, v.Scale, depth01, share);
                    if (t.Broadleaf)
                        PanoramaRules.PaintBroadleaf(ref img, w, h, it.S.x, it.S.y + 0.5f, hp, fog, PanoramaRules.Haze, (uint)it.Index);
                    else
                        PanoramaRules.PaintConifer(ref img, w, h, it.S.x, it.S.y + 0.5f, hp * (0.85f + 0.3f * PanoramaRules.Hash01((uint)it.Index * 3u + 1u)), sunSide, share,
                            light != null && light.Inside(t.X, t.Z) ? light.At(t.X, t.Z).x : PanoramaRules.ToneFlat, fog, PanoramaRules.Haze, (uint)it.Index);
                    drawn++;
                }
                else if (it.Index > -1000)
                {
                    BuildingIn b = p.S.Buildings[-1 - it.Index];
                    PanoramaRules.PaintBuilding(ref img, ref ft, ref ct, v, b.X, b.Z, f.Height(b.X, b.Z), b.W * BuildingScale, b.D * BuildingScale,
                        b.H * BuildingHeightScale, b.AngleDeg, sun, fog, (uint)(-it.Index));
                }
                else
                {
                    Station st = p.Stations[-1000 - it.Index];
                    PanoramaRules.PaintBuilding(ref img, ref ft, ref ct, v, st.P.x, st.P.y, f.Height(st.P.x, st.P.y), 17f * BuildingScale, 11f * BuildingScale,
                        7f * BuildingHeightScale, st.AngDeg, sun, fog, (uint)(-it.Index));
                }
            }
            r.TreesDrawn = drawn;
        }

        /// <summary>Lift ropes (station to station, a little above the trees) and towers, tested against the terrain.</summary>
        private static void LiftLines(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            var img = new ColorBuf { A = r.Img };
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            Field f = p.F;
            const float ropeM = 13f, clearM = 10f;
            for (int l = 0; l < p.S.Lifts.Count; l++)
            {
                LiftIn lift = p.S.Lifts[l];
                float2 dir = math.normalizesafe(lift.Top - lift.Base);
                float2 a = lift.Base - dir * Prepared.StationOffsetM * 0.4f, b = lift.Top + dir * Prepared.StationOffsetM * 0.4f;
                float ha = f.Height(a.x, a.y) + ropeM, hb = f.Height(b.x, b.y) + ropeM;
                float len = math.distance(a, b);
                int n = math.max(2, (int)math.ceil(len / 3f));
                float3 prev = default;
                bool prevVis = false;
                for (int i = 0; i <= n; i++)
                {
                    float t = i / (float)n;
                    float2 q = math.lerp(a, b, t);
                    float hr = math.max(math.lerp(ha, hb, t), f.Height(q.x, q.y) + clearM);
                    float3 s = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, hr);
                    bool vis = PointVisible(r, s);
                    if (i > 0 && vis && prevVis)
                    {
                        float fog = FogOf(v, s.z);
                        PanoramaRules.PaintLine(ref img, v.Width, v.Height, prev.xy, s.xy, math.lerp(PanoramaRules.LiftSteel, PanoramaRules.Haze, fog), 1.15f, 0.95f);
                    }
                    prev = s;
                    prevVis = vis;
                }
                foreach (float2 tw in p.Towers[l])
                {
                    float g = f.Height(tw.x, tw.y);
                    float t = math.saturate(math.dot(tw - a, b - a) / math.max(len * len, 1f));
                    float hr = math.max(math.lerp(ha, hb, t), g + clearM);
                    float3 s0 = PanoramaRules.Project(ref ft, ref ct, v, tw.x, tw.y, g), s1 = PanoramaRules.Project(ref ft, ref ct, v, tw.x, tw.y, hr);
                    if (!PointVisible(r, s0))
                        continue;
                    float fog = FogOf(v, s0.z);
                    float3 col = math.lerp(PanoramaRules.LiftSteel, PanoramaRules.Haze, fog);
                    PanoramaRules.PaintLine(ref img, v.Width, v.Height, s0.xy, s1.xy, col, 1.5f, 0.95f);
                    float arm = math.max(2.5f, 5f * v.Scale);
                    PanoramaRules.PaintLine(ref img, v.Width, v.Height, s1.xy + new float2(-arm, 0f), s1.xy + new float2(arm, 0f), col, 1.2f, 0.95f);
                }
            }
        }

        // ---- output -------------------------------------------------------------------------------------------------------------------

        public static byte[] ToRgb(float[] img)
        {
            var b = new byte[img.Length];
            for (int i = 0; i < img.Length; i++)
                b[i] = (byte)math.clamp((int)math.round(img[i]), 0, 255);
            return b;
        }
    }
}
