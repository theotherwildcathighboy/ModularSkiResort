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
        public float W;       // the framing weight (PanoContent.W)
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
        /// <summary>The box of the pale trails (a part's picture): the raster covers them too.</summary>
        public float2 PaleMin, PaleMax;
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
        public float[] Cover, Stand, ConShare, RawConifers;
        public float[] BuildingK;   // painted exaggeration per building (ComputeBuildingK)
        public bool[] LoneSingle;   // an open-snow conifer with no other conifer within LoneClumpM (Renderer.LoneSingles, lazy)
        public int FillersAdded;
        // the valley floor under the backdrop: the lowest ground within ValleyRadiusM (a separable min filter of the backdrop grid)
        public float[] Valley;
        public const float ValleyRadiusM = 640f;

        public const float RasterCellM = 2f;
        public const float StationOffsetM = 9f;
        /// <summary>A building frames the view when it stands within this distance (m) of a lift line or a trail edge.</summary>
        public const float ContentNearM = 200f;

        public static Prepared Of(Scene s)
        {
            s.SmoothTrails();   // T344 (P3a): the game's PrepareJob smooths before Prepare
            var p = new Prepared { S = s, F = s.Field() };
            p.Build();
            return p;
        }

        private void Build()
        {
            // content: trail spines every 5 m (with their edges), loops (outline + inside), lift ends and ropes, buildings
            TrailLenM = new float[S.Trails.Count];
            float lo = float.MaxValue, hi = float.MinValue;
            float2 cmin = new float2(float.MaxValue), cmax = new float2(float.MinValue), pmin = cmin, pmax = cmax;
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
                if (tr.Pale)
                {
                    foreach (float2 q in tr.Pts)
                    {
                        pmin = math.min(pmin, q);
                        pmax = math.max(pmax, q);
                    }
                    continue;
                }
                int segs = tr.Loop ? n : n - 1;
                float whole = 0f;
                for (int i = 0; i < segs; i++)
                    whole += math.distance(tr.Pts[i], tr.Pts[(i + 1) % n]);
                float perM = whole > 0f ? PanoramaFraming.TrailWeight(whole, tr.Loop) / whole : 0f;
                for (int i = 0; i < segs; i++)
                {
                    float2 a = tr.Pts[i], b = tr.Pts[(i + 1) % n];
                    float len = math.distance(a, b);
                    int k = math.max(1, (int)math.ceil(len / 5f));
                    float2 dir = math.normalizesafe(b - a), side = new float2(-dir.y, dir.x) * math.max(tr.WidthM, 8f) * 0.5f;
                    for (int j = 0; j < k; j++)
                    {
                        float2 q = math.lerp(a, b, (j + 0.5f) / k);
                        Add(new ContentPt { P = q, Trail = tr.Loop ? -1 : t, LenM = tr.Loop ? 0f : len / k, W = perM * len / k });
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
                if (PanoramaParts.BaseShown(lift.Shows))
                    Add(new ContentPt { P = lift.Base - dir * StationOffsetM, H = 14f, Trail = -1, W = PanoramaFraming.StationWeight });
                if (PanoramaParts.TopShown(lift.Shows))
                    Add(new ContentPt { P = lift.Top + dir * StationOffsetM, H = 14f, Trail = -1, W = PanoramaFraming.StationWeight });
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
            // buildings frame the view only near the ski content (a lodge by a trail, a station at a lift): a real city's 700 houses
            // would otherwise pull the frame onto the town and leave the mountain small
            ComputeBuildingK();
            for (int bi = 0; bi < S.Buildings.Count; bi++)
            {
                BuildingIn b = S.Buildings[bi];
                if (b.Shape != PanoramaShapes.House)
                    continue;
                float2 bp = new float2(b.X, b.Z);
                bool near = false;
                foreach (LiftIn l in S.Lifts)
                    near |= l.Shows == PanoramaParts.LiftWhole ? TrailMapRules.DistanceToSegment(bp, l.Base, l.Top) < ContentNearM
                        : l.Shows != PanoramaParts.LiftPale && math.distance(bp, l.Shows == PanoramaParts.LiftBase ? l.Base : l.Top) < ContentNearM;
                foreach (TrailIn tr in S.Trails)
                    for (int i = 0; !near && !tr.Pale && i < tr.Pts.Length - (tr.Loop ? 0 : 1); i++)
                        near = TrailMapRules.DistanceToSegment(bp, tr.Pts[i], tr.Pts[(i + 1) % tr.Pts.Length]) < ContentNearM + tr.WidthM * 0.5f;
                if (!near)
                    continue;
                // the painted footprint's corners (exaggerated as the strokes draw it) and its roof height: a big lodge at the base
                // must not touch the frame's edge
                float kx = BuildingK[bi];
                float a = math.radians(b.AngleDeg);
                float2 ax = new float2(math.cos(a), -math.sin(a)) * (b.W * kx * 0.5f), az = new float2(math.sin(a), math.cos(a)) * (b.D * kx * 0.5f);
                float hp = b.H * kx * PanoramaRules.HeightShareOfScale + math.min(b.W, b.D) * kx * 0.42f;
                foreach (float2 c in new[] { bp - ax - az, bp + ax - az, bp + ax + az, bp - ax + az })
                    Add(new ContentPt { P = c, H = hp, Trail = -1 });
            }
            HLo = lo;
            HHi = math.max(hi, lo + 100f);
            ContentMin = cmin;
            ContentMax = cmax;
            PaleMin = pmin;
            PaleMax = pmax;
            BuildRaster();
            SuppressTrees();
            BuildCover();
            AddFillers();
            BuildValley();
        }

        private void BuildValley()
        {
            HeightGrid g = S.Back ?? S.Main;
            int n = g.Cols, m = g.Rows, rad = math.max(1, (int)(ValleyRadiusM / g.CellM));
            var tmp = new float[n * m];
            Valley = new float[n * m];
            for (int r = 0; r < m; r++)
                for (int c = 0; c < n; c++)
                {
                    float lo = float.MaxValue;
                    for (int k = math.max(0, c - rad); k <= math.min(n - 1, c + rad); k++)
                        lo = math.min(lo, g.H[r * n + k]);
                    tmp[r * n + c] = lo;
                }
            for (int r = 0; r < m; r++)
                for (int c = 0; c < n; c++)
                {
                    float lo = float.MaxValue;
                    for (int k = math.max(0, r - rad); k <= math.min(m - 1, r + rad); k++)
                        lo = math.min(lo, tmp[k * n + c]);
                    Valley[r * n + c] = lo;
                }
        }

        public float ValleyAt(float x, float z)
        {
            HeightGrid g = S.Back ?? S.Main;
            int c = math.clamp((int)math.round((x - g.MinX) / g.CellM), 0, g.Cols - 1), r = math.clamp((int)math.round((z - g.MinZ) / g.CellM), 0, g.Rows - 1);
            return Valley[r * g.Cols + c];
        }

        private void BuildRaster()
        {
            float pad = 160f;
            float2 cmin = math.min(ContentMin, PaleMin), cmax = math.max(ContentMax, PaleMax);
            // PanoramaWork.Prepare: 2 m cells, coarser over a resort wider than RasterMaxCells of them
            RCell = math.max(RasterCellM, (math.max(cmax.x - cmin.x, cmax.y - cmin.y) + 2f * pad) / PanoramaPasses.RasterMaxCells);
            RMinX = cmin.x - pad;
            RMinZ = cmin.y - pad;
            RCols = (int)math.ceil((cmax.x - cmin.x + 2f * pad) / RCell) + 1;
            RRows = (int)math.ceil((cmax.y - cmin.y + 2f * pad) / RCell) + 1;
            int n = RCols * RRows;
            RGroomed = new float[n];
            RNatural = new float[n];
            RBowl = new float[n];
            RId = new short[n];
            for (int i = 0; i < n; i++)
                RId[i] = -1;
            float soft = PanoramaRules.SwathFeatherM;
            for (int t = 0; t < S.Trails.Count; t++)
            {
                TrailIn tr = S.Trails[t];
                float[] layer = tr.Kind == PanoramaRules.SwathBowl ? RBowl : tr.Kind == PanoramaRules.SwathNatural || tr.Kind == PanoramaRules.SwathGlade ? RNatural : RGroomed;
                float strength = tr.Kind == PanoramaRules.SwathGlade ? 0.6f : 1f;
                float2 bmin = new float2(float.MaxValue), bmax = new float2(float.MinValue);
                foreach (float2 q in tr.Pts)
                {
                    bmin = math.min(bmin, q);
                    bmax = math.max(bmax, q);
                }
                float half = tr.Loop ? 0f : math.max(tr.WidthM, 8f) * 0.5f;
                bmin -= half + soft * 2f + PanoramaRules.SwathEndFadeM;
                bmax += half + soft * 2f + PanoramaRules.SwathEndFadeM;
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
                            // width: the real corridor, swelling and narrowing along the run (low noise), a ragged feathered edge
                            // (fine noise); the open ends are square and fade out instead of a round cap
                            float wob = (PanoramaRules.Noise(p.x / 70f, p.y / 70f, 31u) - 0.5f) * 2f * PanoramaRules.SwathWidthVar * half
                                      + (PanoramaRules.Noise(p.x / 9f, p.y / 9f, 37u) - 0.5f) * PanoramaRules.SwathRaggedM;
                            float d = DistEnds(p, tr.Pts, out float beyond);
                            cov = math.saturate((half + wob - d) / soft + 0.5f) * math.saturate(1f - beyond / PanoramaRules.SwathEndFadeM);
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

        public static float BrushAt(float u, float vv) => PanoramaRules.Noise(u / 7f, vv / 26f, 1u) * 0.6f + PanoramaRules.Noise(u / 22f, vv / 70f, 2u) * 0.4f;

        public static float StreakAt(float u, float vv) => PanoramaRules.Noise(u / 14f, vv / 60f, 8u) * 0.7f + PanoramaRules.Noise(u / 40f, vv / 140f, 9u) * 0.3f;

        /// <summary>Distance to an open polyline with square ends: beyond either end, the distance across the end segment's extended
        /// line, and <paramref name="beyond"/> = how far past the end along it (0 inside).</summary>
        public static float DistEnds(float2 p, float2[] pts, out float beyond)
        {
            int n = pts.Length;
            float best = float.MaxValue;
            int bi = 0;
            for (int i = 0; i + 1 < n; i++)
            {
                float d = TrailMapRules.DistanceToSegment(p, pts[i], pts[i + 1]);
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
                float2 a = pts[0], dir = math.normalizesafe(pts[1] - pts[0]);
                float t = math.dot(p - a, dir);
                if (t < 0f)
                {
                    beyond = -t;
                    best = math.abs(math.dot(p - a, new float2(-dir.y, dir.x)));
                }
            }
            if (bi == n - 2)
            {
                float2 a = pts[n - 1], dir = math.normalizesafe(pts[n - 1] - pts[n - 2]);
                float t = math.dot(p - a, dir);
                if (t > 0f)
                {
                    beyond = t;
                    best = math.abs(math.dot(p - a, new float2(-dir.y, dir.x)));
                }
            }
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
        private const float BuildingYardM = 5f;

        private void SuppressTrees()
        {
            for (int i = 0; i < S.Trees.Count; i++)
            {
                TreeRow t = S.Trees[i];
                float2 tp = new float2(t.X, t.Z);
                // T352f fix round (M10): the forest thins out before the main grid's edge (PanoramaWork.SuppressTree)
                if (S.Main != null && !PanoramaRules.TreeEdgeKept(i, PanoramaRules.TreeEdgeKeep(tp, S.Main.MinX, S.Main.MinZ,
                        S.Main.MinX + (S.Main.Cols - 1) * S.Main.CellM, S.Main.MinZ + (S.Main.Rows - 1) * S.Main.CellM)))
                {
                    TreesSuppressed++;
                    continue;
                }
                float keep = 1f;
                foreach (TrailIn tr in S.Trails)
                {
                    bool inside = tr.Loop
                        ? Fixture.InPolygon(tp, tr.Pts) || Dist(tp, tr.Pts, true) < PanoramaRules.TrailClearPadM
                        : Dist(tp, tr.Pts, false) < math.max(tr.WidthM, 8f) * 0.5f * PanoramaRules.TrailClearScale + PanoramaRules.TrailClearPadM;
                    if (!inside)
                        continue;
                    float k = tr.Kind == PanoramaRules.SwathBowl ? PanoramaRules.KeepBowl : tr.Kind == PanoramaRules.SwathGlade ? PanoramaRules.KeepGlade
                        : tr.Kind == PanoramaRules.SwathNatural ? PanoramaRules.KeepNatural : PanoramaRules.KeepGroomed;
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
                // a building's painted footprint plus a yard (P0f): the enlarged strokes of trees there cut the walls into tree
                // shapes (the "orange trees" in the village were wall pixels between strokes)
                for (int b = 0; b < S.Buildings.Count && !onLift; b++)
                {
                    BuildingIn bi = S.Buildings[b];
                    float a = math.radians(bi.AngleDeg), k = BuildingK[b];
                    float2 d = new float2(t.X - bi.X, t.Z - bi.Z);
                    float lx = math.abs(d.x * math.cos(a) - d.y * math.sin(a)), lz = math.abs(d.x * math.sin(a) + d.y * math.cos(a));
                    onLift = lx < bi.W * k * 0.5f + BuildingYardM && lz < bi.D * k * 0.5f + BuildingYardM;
                }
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
            var bCounts = new FloatBuf { A = new float[CCells * CCells] };
            var bShares = new FloatBuf { A = new float[CCells * CCells] };
            var cCounts = new FloatBuf { A = new float[CCells * CCells] };
            var cShares = new FloatBuf { A = new float[CCells * CCells] };
            RawConifers = new float[CCells * CCells];
            foreach (TreeRow t in Trees)
            {
                int cell = TrailMapRules.ForestCellOf(t.X, t.Z, new float2(CMinX, CMinZ), size, CCells);
                if (cell >= 0 && t.State != PanoramaRules.DeadState)
                {
                    if (t.Broadleaf)
                        counts.A[cell] += 1f;   // broadleaf only (the mass reads it through the conifer share)
                    bCounts.A[cell] += 1f;   // the stand: every live tree at full weight
                    if (!t.Broadleaf)
                    {
                        cCounts.A[cell] += 1f;
                        RawConifers[cell] += 1f;
                    }
                }
            }
            // ForestShares blurs (ForestBlurM) and leaves the blurred counts in its first argument; the painting reads its own
            // calibrations from those (MassCover, StandCover), not the trail map's
            // the mass blurs three times (sigma about 21 m): a painted conifer is drawn larger than its crown, so the mass must reach as
            // far as the strokes do, and a scatter of clumps must close into one stand
            for (int pass = 0; pass < PanoramaRules.MassBlurPasses; pass++)
            {
                TrailMapRules.ForestShares(ref counts, ref shares, CCells, CCell);
                TrailMapRules.ForestShares(ref cCounts, ref cShares, CCells, CCell);
            }
            TrailMapRules.ForestShares(ref bCounts, ref bShares, CCells, CCell);
            float perHa = 10000f / (CCell * CCell);
            Cover = new float[CCells * CCells];
            Stand = new float[CCells * CCells];
            ConShare = new float[CCells * CCells];
            for (int i = 0; i < Stand.Length; i++)
            {
                float cB = cCounts.A[i], bB = counts.A[i], all = cB + bB;
                ConShare[i] = all > 1e-4f ? math.saturate(cB / all) : 0f;
                Cover[i] = PanoramaRules.MassCover(PanoramaRules.MassDensity(cB, bB, ConShare[i]) * perHa);
                Stand[i] = PanoramaRules.StandCover(bCounts.A[i] * perHa);
            }
        }

        /// <summary>Filler conifers inside the mass (PanoramaRules.FillerPerHa): stable hash positions per cover cell, never in a
        /// trail or on a lift line, the scene's median conifer height. Added after the cover grids, so they do not feed them.</summary>
        /// <summary>Per building, the painted exaggeration: the longest-side cap (BuildingExaggeration), then the neighbor cap: the
        /// painted footprint stays within NeighborAreaRatio x the median painted footprint of the buildings and lift stations within
        /// NeighborM (a summit lodge next to one station must not paint as a barn; a base lodge among huts stays a lodge).</summary>
        private void ComputeBuildingK()
        {
            int n = S.Buildings.Count;
            BuildingK = new float[n];
            var k0 = new float[n];
            for (int i = 0; i < n; i++)
                k0[i] = S.Buildings[i].Shape != PanoramaShapes.House ? 1f : PanoramaRules.BuildingExaggeration(math.max(S.Buildings[i].W, S.Buildings[i].D), S.Buildings[i].Kind == "lodge");
            float stK = PanoramaRules.BuildingExaggeration(17f, false), stArea = 17f * 11f * stK * stK;
            var areas = new List<float>();
            for (int i = 0; i < n; i++)
            {
                BuildingIn b = S.Buildings[i];
                float2 bp = new float2(b.X, b.Z);
                areas.Clear();
                for (int j = 0; j < n; j++)
                    if (j != i && S.Buildings[j].Shape == PanoramaShapes.House && math.distance(bp, new float2(S.Buildings[j].X, S.Buildings[j].Z)) < PanoramaRules.NeighborM)
                        areas.Add(S.Buildings[j].W * S.Buildings[j].D * k0[j] * k0[j]);
                foreach (Station st in Stations)
                    if (math.distance(bp, st.P) < PanoramaRules.NeighborM)
                        areas.Add(stArea);
                BuildingK[i] = k0[i];
                if (areas.Count == 0)
                    continue;
                areas.Sort();
                BuildingK[i] = PanoramaRules.NeighborCappedK(k0[i], b.W * b.D, areas[areas.Count / 2]);
            }
            // T352a: the spacing cap (PanoramaRules.SpacingPair), the same loops as the port
            for (int pass = 0; pass < PanoramaRules.SpacingPasses; pass++)
                for (int i = 0; i < n; i++)
                {
                    BuildingIn a = S.Buildings[i];
                    for (int j = i + 1; j < n; j++)
                    {
                        BuildingIn o = S.Buildings[j];
                        if (math.abs(a.X - o.X) >= PanoramaRules.NeighborM || math.abs(a.Z - o.Z) >= PanoramaRules.NeighborM)
                            continue;
                        float2 kk = PanoramaRules.SpacingPair(new float2(a.X, a.Z), a.W, a.D, a.AngleDeg, BuildingK[i],
                            new float2(o.X, o.Z), o.W, o.D, o.AngleDeg, BuildingK[j], false);
                        BuildingK[i] = kk.x;
                        BuildingK[j] = kk.y;
                    }
                    foreach (Station st in Stations)
                    {
                        if (math.abs(a.X - st.P.x) >= PanoramaRules.NeighborM || math.abs(a.Z - st.P.y) >= PanoramaRules.NeighborM)
                            continue;
                        float2 kk = PanoramaRules.SpacingPair(new float2(a.X, a.Z), a.W, a.D, a.AngleDeg, BuildingK[i], st.P, 17f, 11f, st.AngDeg, stK, true);
                        BuildingK[i] = kk.x;
                    }
                }
        }

        private void AddFillers()
        {
            var hs = new List<float>();
            foreach (TreeRow t in Trees)
                if (!t.Broadleaf && t.State != PanoramaRules.DeadState)
                    hs.Add(t.HeightM);
            if (hs.Count == 0)
                return;
            hs.Sort();
            float hMed = hs[hs.Count / 2];
            float cellHa = CCell * CCell / 10000f;
            for (int cz = 0; cz < CCells; cz++)
                for (int cx = 0; cx < CCells; cx++)
                {
                    int i = cz * CCells + cx;
                    float cov = Cover[i];
                    if (cov < PanoramaRules.FillerFromCover)
                        continue;
                    float deficit = Renderer.Look.FillerPerHa * cov * cellHa - RawConifers[i];
                    int n = (int)math.floor(deficit + PanoramaRules.Hash01((uint)i * 977u + 31u));
                    for (int k = 0; k < n; k++)
                    {
                        float x = CMinX + (cx + PanoramaRules.Hash01((uint)(i * 8 + k) * 131u + 7u)) * CCell;
                        float z = CMinZ + (cz + PanoramaRules.Hash01((uint)(i * 8 + k) * 197u + 11u)) * CCell;
                        if (x > S.Main.MaxX || z > S.Main.MaxZ)
                            continue;
                        TrailAt(x, z, out float g, out float nat, out float bowl, out _);
                        if (g + nat + bowl > 0.02f)
                            continue;
                        if (F.WaterCoverAt(x, z) > PanoramaPasses.WaterNoFillerCover)
                            continue;   // T352c: no filler on water
                        bool onLift = false;
                        foreach (LiftIn l in S.Lifts)
                            onLift |= TrailMapRules.DistanceToSegment(new float2(x, z), l.Base, l.Top) < 8f;
                        if (onLift)
                            continue;
                        float hj = hMed * (0.8f + 0.4f * PanoramaRules.Hash01((uint)(i * 8 + k) * 271u + 13u));
                        Trees.Add(new TreeRow { X = x, Z = z, Y = F.Height(x, z), HeightM = hj, CrownW = hj * 0.4f, State = 2, Broadleaf = false });
                        FillersAdded++;
                    }
                }
        }

        public float CoverAt(float x, float z) => GridAt(Cover, x, z);

        public float StandAt(float x, float z) => GridAt(Stand, x, z);

        /// <summary>Forest of either kind for the gates (open snow = neither the conifer cover nor the painted stand).</summary>
        public float ForestAt(float x, float z) => math.max(CoverAt(x, z), StandAt(x, z));

        public float ConiferShareAt(float x, float z) => GridAt(ConShare, x, z);

        private float GridAt(float[] g, float x, float z)
        {
            float gx = (x - CMinX) / CCell - 0.5f, gz = (z - CMinZ) / CCell - 0.5f;
            if (gx < -0.5f || gz < -0.5f || gx > CCells - 0.5f || gz > CCells - 0.5f)
                return 0f;
            int x0 = math.clamp((int)math.floor(gx), 0, CCells - 1), z0 = math.clamp((int)math.floor(gz), 0, CCells - 1);
            int x1 = math.min(x0 + 1, CCells - 1), z1 = math.min(z0 + 1, CCells - 1);
            float tx = math.saturate(gx - x0), tz = math.saturate(gz - z0);
            float a = math.lerp(g[z0 * CCells + x0], g[z0 * CCells + x1], tx);
            float b = math.lerp(g[z1 * CCells + x0], g[z1 * CCells + x1], tx);
            return math.lerp(a, b, tz);
        }
    }

    internal sealed class ViewResult
    {
        public PanoramaRules.View V;
        public float[] FTab, CTab;
        public float[] Depth, Wx, Wz, Wh;
        public float[] Img;   // RGB floats
        public HFloats RoadKeep;   // T356 fix round (M4): the road corridor (Roads to the tree loop of Strokes; PanoramaWork.RoadKeepOn)
        public float[] Ground;   // the painted ground before strokes (RGB): the look gates measure snow on it
        public float[] SunPx;    // direct light per pixel (PanoramaRules.Direct): sun vs shadow for the gates
        public float[] SlopePx;  // ground slope per pixel (degrees): rock vs snow for LG-6
        public float[] LitPx, GPx;   // cast-shadow light and groomed coverage per pixel (the swath edge pass)
        public float[] CanopyPx, SparsePx;   // canopy light and stand thinness per pixel (the forest mass pass)
        public float[] Massed;    // T352c: the image after the forest mass, before strokes (a scene with water only)
        public float[] WaterPx;   // T352c: the water coverage per ground pixel (null: a scene without water), for the water gates
        public int TreesSkipped;     // interior trees the mass carries
        public float PhiMul;
        public float VisibleShare, VisibleWeighted, ForeshortenedShare, BowlVisibleShare;
        public float[] TrailVisible;
        public readonly List<string> LiftFlags = new List<string>();
        public int HiddenLiftEnds;
        public float ContentTopShare, BackdropShare, BackdropShare90, SkyShare;
        public int TreesDrawn, Samples, FgTrees;
        public bool SynthRidge, FarBandPainted;
        public readonly List<TreeRow> FgRows = new List<TreeRow>();   // the view-only frame trees (gate FG-1)
        public List<float2> BroadleafPts = new List<float2>();   // world positions of the drawn broadleaves (gate BL-1)   // the view had no real far range: SynthRidges painted one
        public double MsFrame, MsMarch, MsLight, MsShade, MsStrokes, MsLifts, MsTotal;
        public float ScoreUphill;
        public int Cells;
        public float Score;
    }

    internal static class Renderer
    {
        /// <summary>The art style every picture of this run is painted in (--style).</summary>
        public static PanoramaStyle Look = PanoramaStyle.Of(PanoramaStyle.Classic);
        public const float TopShare = 0.10f, BottomShare = 0.93f, SideShare = 0.045f;
        /// <summary>The summit scan reaches this far (m) to each side of the content: a peak just beside the ski area is the map's
        /// silhouette hero and stays in the frame.</summary>
        public const float SummitSideM = 300f;
        /// <summary>The summit stays at least this share of the frame width from the left and right edges.</summary>
        public const float SummitEdgeShare = 0.12f;
        /// <summary>The front pitch never exceeds this (degrees): steeper reads as a plan map with a bump; a wide frame letterboxes instead.</summary>
        public const float FrontPitchMaxDeg = 50f;
        /// <summary>A building's painted size (w, d, wall height; m): lodges at LodgeScale, the rest and the lift stations at HutScale.</summary>
        private static float3 Dims(float w, float d, float hgt, bool lodge)
        {
            float k = PanoramaRules.BuildingExaggeration(math.max(w, d), lodge);
            return new float3(w * k, d * k, hgt * k * PanoramaRules.HeightShareOfScale);
        }

        private static float3 Dims(Prepared p, int bi)
        {
            BuildingIn b = p.S.Buildings[bi];
            float k = p.BuildingK[bi];
            return new float3(b.W * k, b.D * k, b.H * k * PanoramaRules.HeightShareOfScale);
        }

        private static float3 StationDims => Dims(17f, 11f, 7f, false);

        /// <summary>Screen boxes (x0, y0, x1, y1) of every visible painted building and lift station: the painted footprint corners at
        /// the ground and at the ridge. The label layer keeps names off them (and gate FR-2 counts any that land on one).</summary>
        public static List<float4> BuildingBoxes(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            var ct = new FloatBuf { A = r.CTab };
            var ft = new FloatBuf { A = r.FTab };
            var list = new List<float4>();
            int nb = p.S.Buildings.Count;
            for (int i = 0; i < nb + p.Stations.Count; i++)
            {
                float2 c;
                float ang;
                float3 dm;
                if (i < nb)
                {
                    c = new float2(p.S.Buildings[i].X, p.S.Buildings[i].Z);
                    ang = p.S.Buildings[i].AngleDeg;
                    dm = Dims(p, i);
                }
                else
                {
                    c = p.Stations[i - nb].P;
                    ang = p.Stations[i - nb].AngDeg;
                    dm = StationDims;
                }
                float g = p.F.Height(c.x, c.y);
                float3 sc = PanoramaRules.Project(ref ft, ref ct, v, c.x, c.y, g);
                if (sc.x < -50f || sc.y < -50f || sc.x > v.Width + 50f || sc.y > v.Height + 50f || !PointVisible(r, sc))
                    continue;
                float a = math.radians(ang);
                float2 ax = new float2(math.cos(a), -math.sin(a)) * (dm.x * 0.5f), az = new float2(math.sin(a), math.cos(a)) * (dm.y * 0.5f);
                float top = dm.z + math.min(dm.x, dm.y) * 0.42f;
                float4 bx = new float4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
                foreach (float2 q in new[] { c - ax - az, c + ax - az, c + ax + az, c - ax + az })
                    foreach (float hh in new[] { 0f, top })
                    {
                        float3 s = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, g + hh);
                        bx = new float4(math.min(bx.x, s.x), math.min(bx.y, s.y), math.max(bx.z, s.x), math.max(bx.w, s.y));
                    }
                list.Add(bx);
            }
            return list;
        }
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
            // T352d (PanoramaWork.Frame): the foreground band when a kept road runs near the base anchor
            HFloats roads = RoadRecords(p.S);
            bool hasBase = BaseOf(p.S, out float2 baseAt);
            int band = PanoramaRoads.HasBandRoad(ref roads, baseAt, hasBase) ? 1 : 0;
            float bandAspect = h * (PanoramaPasses.BottomShareOf(band) - TopShare) / (w * (1f - 2f * SideShare));
            float bestErr = float.MaxValue;
            foreach (float mul in new[] { 0.78f, 0.88f, 1f, 1.12f, 1.25f })
            {
                ViewResult r = FrameAt(p, az, w, h, center, mul, out float aspect, band, roads, baseAt);
                float err = math.abs(math.log(aspect / bandAspect)) + 0.25f * math.abs(math.log(mul));
                if (err < bestErr)
                {
                    bestErr = err;
                    res = r;
                }
            }
            return res;
        }

        /// <summary>T352d: the scene's kept roads as the snapshot's records (PanoramaRoads.Head layout), as Parity.Work writes them.</summary>
        internal static HFloats RoadRecords(Scene s)
        {
            HFloats r = HFloats.New();
            foreach (RoadIn rd in s.Roads)
            {
                r.Add(rd.Pts.Length);
                r.Add(rd.WidthM);
                r.Add(rd.Kind);
                r.Add(rd.Name);
                foreach (float3 q in rd.Pts)
                {
                    r.Add(q.x);
                    r.Add(q.y);
                    r.Add(q.z);
                }
            }
            return r;
        }

        /// <summary>T352d: the base anchor (PanoramaRoads.BaseAnchor) of the scene's lifts and lodge-kind buildings.</summary>
        internal static bool BaseOf(Scene s, out float2 at)
        {
            var lifts = HItems<PanoLift>.New();
            foreach (LiftIn l in s.Lifts)
                lifts.Add(new PanoLift { Base = l.Base, Shows = l.Shows });
            var buildings = HItems<PanoBuilding>.New();
            foreach (BuildingIn b in s.Buildings)
                buildings.Add(new PanoBuilding { X = b.X, Z = b.Z, Lodge = b.Kind == "lodge" ? 1 : 0 });
            return PanoramaRoads.BaseAnchor(ref lifts, ref buildings, out at);
        }

        private static ViewResult FrameAt(Prepared p, float az, int w, int h, float2 center, float mul, out float aspect, int band, HFloats roads, float2 baseAt)
        {
            float phi0 = math.clamp(PanoramaRules.PhiFrontDeg * mul, 34f, FrontPitchMaxDeg), phi1 = math.clamp(PanoramaRules.PhiBackDeg * mul, 16f, 30f);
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
            // the summit behind the content: terrain within the content's lateral range up to KeepM behind it; a higher top within
            // SummitSideM beside it widens the frame to keep it
            float l0 = lMin, l1 = lMax, hTop = p.HHi, hSum = float.MinValue, lSum = 0f;
            for (int i = 0; i <= 64 && !p.S.Part; i++)
                for (int j = 0; j <= 48; j++)
                {
                    float l = math.lerp(l0 - SummitSideM, l1 + SummitSideM, i / 64f), d = math.lerp(dA, dB + PanoramaRules.KeepM, j / 48f);
                    float2 q = PanoramaRules.WorldOf(v, l, d);
                    float hq = f.Height(q.x, q.y);
                    bool inside = l >= l0 && l <= l1;
                    if ((inside || hq > hTop + 5f) && hq > hSum)
                    {
                        hSum = hq;
                        lSum = l;
                    }
                    if (!inside && hq <= hTop + 5f)
                        continue;
                    uMax = math.max(uMax, PanoramaRules.UpOf(ref ft, ref ct, v, d, hq));
                    if (!inside)
                    {
                        lMin = math.min(lMin, l);
                        lMax = math.max(lMax, l);
                    }
                }
            // the summit keeps SummitEdgeShare of the frame width from either side edge (a peak in the corner reads as cropped): the
            // frame is about (lMax - lMin) x 1.19 wide after the pads, so the room beside the summit grows by 0.166 of the far side
            if (hSum > float.MinValue)
                for (int it = 0; it < 2; it++)
                {
                    float room = SummitEdgeShare / (1f - SummitEdgeShare * 1.19f) * 1.19f;
                    lMax = math.max(lMax, lSum + room * (lSum - lMin));
                    lMin = math.min(lMin, lSum - room * (lMax - lSum));
                }
            if (band != 0)
                uMin = PanoramaRoads.BandUMin(uMin, uMax, PanoramaRoads.BandRoadUp(ref roads, ref f, ref ft, ref ct, v, baseAt));   // T352d
            if (Framing == PanoramaFraming.Fitted)
            {
                HFloats samples = HFloats.New(), bins = HFloats.New();
                int count = 0;
                foreach (ContentPt c in p.Content)
                {
                    if (c.W <= 0f)
                        continue;
                    samples.Add(PanoramaRules.LateralOf(v, c.P.x, c.P.y));
                    samples.Add(PanoramaRules.RawUpOf(ref ft, ref ct, v, PanoramaRules.DepthOf(v, c.P.x, c.P.y), f.Height(c.P.x, c.P.y)));
                    samples.Add(c.W);
                    count++;
                }
                float bandAspect = h * (PanoramaPasses.BottomShareOf(band) - TopShare) / (w * (1f - 2f * SideShare));
                PanoramaFraming.Squeeze(ref v, ref samples, count, ref bins, bandAspect, ref lMin, ref lMax, ref uMin, ref uMax);
            }
            float span = uMax - uMin;
            uMin -= 0.02f * span;
            float lPad = 0.04f * (lMax - lMin);
            aspect = (uMax - uMin) / (lMax - lMin + 2f * lPad);
            PanoramaRules.Fit(ref v, lMin - lPad, lMax + lPad, uMin, uMax, w, h, TopShare, PanoramaPasses.BottomShareOf(band), SideShare);
            if (Framing == PanoramaFraming.Fitted && (v.FrontDrop = PanoramaFraming.FrontShort(ref f, ref ft, ref ct, v)) > 0f)
                PanoramaRules.BuildTables(v, ref ft, ref ct);
            res.ContentTopShare = (v.RowBase - uMax * v.Scale) / h;
            // the backdrop bend: the far range stays a backdrop. Per column (64 samples): the rows the far terrain shows above the resort
            // silhouette; their 75th percentile at most FarBandShare of the height, and the highest far peak under a sky margin. Else KFar
            // (the far vertical scale) drops, by bisection.
            bool FarTooBig()
            {
                float l0 = PanoramaRules.LateralAt(v, 0f), l1 = PanoramaRules.LateralAt(v, w);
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
            // PanoramaWork.ScanScore: a bowl's outline counts as a trail does
            if (Framing == PanoramaFraming.Fitted)
                foreach (ContentPt c in p.Content)
                    if (c.Trail < 0 && c.W > 0f && c.H == 0f && PointVisible(r, PanoramaRules.Project(ref ft, ref ct, v, c.P.x, c.P.y, f.Height(c.P.x, c.P.y) + 0.5f)))
                        weighted += c.W;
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
                int shows = p.S.Lifts[st.Lift].Shows;
                if ((st.Top ? PanoramaParts.TopShown(shows) : PanoramaParts.BaseShown(shows)) && !PointVisible(r, s))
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
                if (l.Shows != PanoramaParts.LiftPale)
                    sum += math.normalizesafe(l.Top - l.Base);
            if (math.lengthsq(sum) < 1e-6f)
                return 0f;
            return math.degrees(math.atan2(sum.x, sum.y));   // 0 = north (+z), 90 = east
        }

        /// <summary>How far the shown lifts agree on a direction (PanoramaWork.ScanAzimuth).</summary>
        private static float UphillAgree(Prepared p)
        {
            float2 sum = float2.zero;
            int n = 0;
            foreach (LiftIn l in p.S.Lifts)
                if (l.Shows != PanoramaParts.LiftPale)
                {
                    sum += math.normalizesafe(l.Top - l.Base);
                    n++;
                }
            return math.length(sum) / math.max(1, n);
        }

        /// <summary>The framing this run paints with (PanoramaState.Framing): Fitted, or Plain with PT_FRAMING=0 (the before pictures).</summary>
        public static int Framing = Environment.GetEnvironmentVariable("PT_FRAMING") == "0" ? PanoramaFraming.Plain : PanoramaFraming.Fitted;

        /// <summary>The picture cells a visible trail crosses (PanoramaWork.Cells).</summary>
        public static int CellsOf(Prepared p, ViewResult r)
        {
            const int n = PanoramaFraming.Cells;
            bool open = Array.Exists(p.TrailLenM, m => m > 0f);
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            Field f = p.F;
            var hit = new bool[n * n];
            int count = 0;
            foreach (ContentPt c in p.Content)
            {
                if (c.W <= 0f || c.H > 0f || open && c.Trail < 0)
                    continue;
                float3 s = PanoramaRules.Project(ref ft, ref ct, r.V, c.P.x, c.P.y, f.Height(c.P.x, c.P.y) + 0.5f);
                int cell = (int)math.clamp(s.y * n / r.V.Height, 0f, n - 1f) * n + (int)math.clamp(s.x * n / r.V.Width, 0f, n - 1f);
                if (hit[cell] || !PointVisible(r, s))
                    continue;
                hit[cell] = true;
                count++;
            }
            return count;
        }

        /// <summary>The share of the view that shows water (PanoramaWork.WaterShare).</summary>
        private static float WaterShare(Prepared p, ViewResult r)
        {
            const int n = 48;
            int wet = 0;
            for (int i = 0; p.F.HasW && i < n * n; i++)
            {
                int at = (int)((i / n + 0.5f) * r.V.Height / n) * r.V.Width + (int)((i % n + 0.5f) * r.V.Width / n);
                wet += !PanoramaRules.IsSky(r.Depth[at]) && p.F.WaterCoverAt(r.Wx[at], r.Wz[at]) > 0.5f ? 1 : 0;
            }
            return wet / (float)(n * n);
        }

        public static List<ViewResult> ScanAzimuths(Prepared p, int w, int h, int steps)
        {
            float up = UphillAz(p), agree = UphillAgree(p), trailM = 0f;
            foreach (float m in p.TrailLenM)
                trailM += m;
            var list = new List<ViewResult>();
            for (int i = 0; i < steps; i++)
            {
                float az = i * 360f / steps;
                ViewResult r = Frame(p, az, w, h);
                March(p, r);
                Visibility(p, r);
                r.ScoreUphill = math.cos(math.radians(az - up));
                r.Score = PanoramaRules.AzimuthScore(r.VisibleWeighted, r.ScoreUphill, r.HiddenLiftEnds);
                r.Cells = CellsOf(p, r);
                if (Framing == PanoramaFraming.Fitted)
                    r.Score = PanoramaFraming.ViewScore(r.Score, r.Cells, trailM, r.ScoreUphill, agree, r.V) * PanoramaFraming.WaterWorth(WaterShare(p, r));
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
            r.V.SunSign = SunSide(p, r.V);
            r.MsFrame = sw.Elapsed.TotalMilliseconds;
            March(p, r);
            r.MsMarch = sw.Elapsed.TotalMilliseconds - r.MsFrame;
            double t0 = sw.Elapsed.TotalMilliseconds;
            LightGrid main = LightGrid.Build(p, r, true), back = LightGrid.Build(p, r, false);
            r.MsLight = sw.Elapsed.TotalMilliseconds - t0;
            t0 = sw.Elapsed.TotalMilliseconds;
            Shade(p, r, main, back);
            SynthRidges(r);
            FarBand(r);
            SwathEdges(r);
            r.Ground = (float[])r.Img.Clone();
            ForestMass(p, r);
            r.Massed = p.F.HasW ? (float[])r.Img.Clone() : null;   // T352c: the forest mass's result, for PB-water (none on water)
            r.MsShade = sw.Elapsed.TotalMilliseconds - t0;
            t0 = sw.Elapsed.TotalMilliseconds;
            Roads(p, r);   // T344 (P3a): under the trees
            int fg = ForegroundGroups(p, r);
            Strokes(p, r, main);
            p.Trees.RemoveRange(p.Trees.Count - fg, fg);
            ForegroundWash(r);
            LiftLines(p, r);
            Labels.BakeLines(p, r);
            PaperPass(r);
            r.MsStrokes = sw.Elapsed.TotalMilliseconds - t0;
            t0 = sw.Elapsed.TotalMilliseconds;
            r.MsLifts = sw.Elapsed.TotalMilliseconds - t0;
            r.MsTotal = sw.Elapsed.TotalMilliseconds;
            Visibility(p, r);
            return r;
        }

        /// <summary>The sun's side for a view: the side that puts more trail length in direct sun (left wins ties within 5 %).</summary>
        public static float SunSide(Prepared p, PanoramaRules.View v)
        {
            Field f = p.F;
            float best = -1f, side = -1f;
            foreach (float sign in new[] { -1f, 1f })
            {
                float3 sun = PanoramaRules.SunDir(v.AzDeg, sign);
                float lit = 0f, total = 0f;
                for (int i = 0; i < p.Content.Count; i += 2)
                {
                    ContentPt c = p.Content[i];
                    if (c.Trail < 0)
                        continue;
                    total += c.LenM;
                    if (PanoramaRules.Direct(PanoramaRules.LightCell(ref f, c.P.x, c.P.y, 6f, sun)) >= 0.45f)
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

        /// <summary>The world-space light map: LightCell per cell over the main grid (only cells the frame can show) or the backdrop.</summary>
        internal sealed class LightGrid
        {
            public float MinX, MinZ, Cell;
            public int Cols, Rows;
            public float[] L;   // Stride per cell: tone, lit, open, slope, bounce, fall x, fall z
            public const int Stride = 7;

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
                lg.L = new float[lg.Cols * lg.Rows * Stride];
                Field f = p.F;
                float3 sun = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
                float span = math.max(lg.Cell, main ? 6f : 24f);
                float lMin = PanoramaRules.LateralAt(v, 0f) - 80f, lMax = PanoramaRules.LateralAt(v, v.Width) + 80f;
                for (int rr = 0; rr < lg.Rows; rr++)
                    for (int c = 0; c < lg.Cols; c++)
                    {
                        float x = lg.MinX + c * lg.Cell, z = lg.MinZ + rr * lg.Cell;
                        float l = PanoramaRules.LateralOf(v, x, z), d = PanoramaRules.DepthOf(v, x, z);
                        if (l < lMin || l > lMax || d < v.DMin - 80f)
                            continue;
                        PanoramaRules.LightSample o = PanoramaRules.LightCell(ref f, x, z, span, sun);
                        int i = (rr * lg.Cols + c) * Stride;
                        lg.L[i] = o.Tone;
                        lg.L[i + 1] = o.Lit;
                        lg.L[i + 2] = o.Open;
                        lg.L[i + 3] = o.SlopeDeg;
                        lg.L[i + 4] = o.Bounce;
                        lg.L[i + 5] = o.Fall.x;
                        lg.L[i + 6] = o.Fall.y;
                    }
                return lg;
            }

            public bool Inside(float x, float z) => x >= MinX && z >= MinZ && x <= MinX + (Cols - 1) * Cell && z <= MinZ + (Rows - 1) * Cell;

            public PanoramaRules.LightSample At(float x, float z)
            {
                float gx = math.clamp((x - MinX) / Cell, 0f, Cols - 1.001f), gz = math.clamp((z - MinZ) / Cell, 0f, Rows - 1.001f);
                int x0 = (int)gx, z0 = (int)gz;
                float tx = gx - x0, tz = gz - z0;
                int i00 = (z0 * Cols + x0) * Stride, i10 = i00 + Stride, i01 = i00 + Cols * Stride, i11 = i01 + Stride;
                float w00 = (1f - tx) * (1f - tz), w10 = tx * (1f - tz), w01 = (1f - tx) * tz, w11 = tx * tz;
                float V(int k) => L[i00 + k] * w00 + L[i10 + k] * w10 + L[i01 + k] * w01 + L[i11 + k] * w11;
                return new PanoramaRules.LightSample { Tone = V(0), Lit = V(1), Open = V(2), SlopeDeg = V(3), Bounce = V(4), Fall = new float2(V(5), V(6)) };
            }

            public static PanoramaRules.LightSample Default => new PanoramaRules.LightSample { Tone = PanoramaRules.ToneFlat, Lit = 1f, Open = 1f, Bounce = 0.5f };
        }

        /// <summary>Aerial perspective by depth: a light step inside the resort, then the backdrop's haze (FarFogOf adds the valley haze).</summary>
        public static float FogOf(PanoramaRules.View v, float d) =>
            0.14f * math.saturate((d - v.DA) / math.max(v.DB - v.DA, 1f)) + 0.22f * math.smoothstep(v.DB + PanoramaRules.KeepM, v.DB + PanoramaRules.KeepM + 2600f, d);

        /// <summary>The backdrop plane share of a depth: 0 at the near range .. 1 at the horizon.</summary>
        public static float FarDepthOf(PanoramaRules.View v, float d, float dMax) =>
            math.saturate((d - v.DB - PanoramaRules.KeepM - 900f) / math.max(dMax - v.DB - PanoramaRules.KeepM - 900f, 1f));

        /// <summary>Backdrop haze: by depth (planes step lighter) and pooled in the valleys (each plane's base hazy, its top crisp).</summary>
        public static float FarFogOf(Prepared p, PanoramaRules.View v, float d, float dMax, float x, float z, float h)
        {
            float valley = 1f - math.smoothstep(0f, PanoramaRules.ValleyHazeM, h - p.ValleyAt(x, z));
            return 0.06f + 0.30f * FarDepthOf(v, d, dMax) + 0.34f * valley * (0.5f + 0.5f * FarDepthOf(v, d, dMax));
        }

        public static float FarOf(PanoramaRules.View v, float d) => math.smoothstep(v.DB + PanoramaRules.KeepM, v.DB + PanoramaRules.KeepM + 900f, d);

        private static void Shade(Prepared p, ViewResult r, LightGrid main, LightGrid back)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            r.Img = new float[w * h * 3];
            r.SunPx = new float[w * h];
            r.SlopePx = new float[w * h];
            r.LitPx = new float[w * h];
            r.GPx = new float[w * h];
            r.CanopyPx = new float[w * h];
            r.SparsePx = new float[w * h];
            r.WaterPx = p.F.HasW ? new float[w * h] : null;
            float3 sun3 = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float2 toSun = math.normalizesafe(new float2(sun3.x, sun3.z));
            var img = new ColorBuf { A = r.Img };
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            float dMax = v.DMin + (v.TableCount - 1) * PanoramaRules.TableStepM;
            // the sky: zenith at the top, pale at the far horizon line (the flat ground at the table end: it converges)
            Field field = p.F;
            FloatBuf wx = new FloatBuf { A = r.Wx }, wz = new FloatBuf { A = r.Wz }, wh = new FloatBuf { A = r.Wh }, depth = new FloatBuf { A = r.Depth };
            float horizon = math.clamp(v.RowBase - PanoramaRules.UpOf(ref ft, ref ct, v, dMax, v.HRef) * v.Scale, 0.15f * h, h);
            float range = p.HHi - p.HLo;
            // the skyline per column (the first ground row), smoothed: clouds and the warm band sit just above it
            var sky = new float[w];
            for (int c = 0; c < w; c++)
            {
                int row = 0;
                while (row < h && PanoramaRules.IsSky(r.Depth[row * w + c]))
                    row++;
                sky[c] = row;
            }
            var skyS = new float[w];
            int sr = math.max(1, w / 24);
            for (int c = 0; c < w; c++)
            {
                float sum = 0f;
                int n = 0;
                for (int k = math.max(0, c - sr); k <= math.min(w - 1, c + sr); k++)
                {
                    sum += sky[k];
                    n++;
                }
                skyS[c] = sum / n;
            }
            for (int row = 0; row < h; row++)
                for (int c = 0; c < w; c++)
                {
                    int i = row * w + c;
                    float d = r.Depth[i];
                    if (PanoramaRules.IsSky(d))
                    {
                        // two or three soft cumulus banks low behind the ranges (scaled to the frame, not streaks)
                        float r01 = row / math.max(horizon, 1f), k = w / 1024f;
                        float n = PanoramaRules.Noise(c / (260f * k), row / (70f * k), 3u) * 0.6f + PanoramaRules.Noise(c / (90f * k), row / (34f * k), 5u) * 0.28f +
                                  PanoramaRules.Noise(c / (30f * k), row / (14f * k), 6u) * 0.12f;
                        float above = (skyS[c] - row) / (0.16f * h);   // 0 at the skyline .. 1 a sixth of the frame up
                        float band = math.smoothstep(-0.1f, 0.2f, above) * (1f - math.smoothstep(0.4f, 0.85f, above));
                        float cloud = math.smoothstep(0.52f, 0.62f, n * band + 0.08f) * Look.Clouds;
                        float baseShade = (1f - math.smoothstep(0.1f, 0.7f, above)) * 0.75f + (0.62f - math.min(n, 0.62f)) * 0.9f;
                        img.Set(i, PanoramaRules.SkyColor(r01, above, cloud, baseShade, n, Look));
                        continue;
                    }
                    float x = r.Wx[i], z = r.Wz[i], hh = r.Wh[i];
                    PanoramaRules.LightSample L = main != null && main.Inside(x, z) && p.F.InMain(x, z) ? main.At(x, z) : back != null ? back.At(x, z) : LightGrid.Default;
                    r.SunPx[i] = PanoramaRules.Direct(L);
                    r.SlopePx[i] = L.SlopeDeg;
                    r.LitPx[i] = L.Lit;
                    p.TrailAt(x, z, out float g, out float nat, out float bowl, out _);
                    r.GPx[i] = g;
                    // fall-line coordinates: u across the slope, v down it (world axes on flat ground)
                    float fl = math.length(L.Fall);
                    float2 fall = fl > 0.02f ? L.Fall / fl : new float2(0f, -1f);
                    // the fall direction snaps to FallSectors directions and the two nearest are blended: rotating world
                    // coordinates by a direction that varies per pixel scrambles them (1 degree at 2 km is 35 m) and reads as scribble
                    PanoramaRules.FallFrames(x, z, fall, out float u, out float vv, out float u1, out float v1, out float fw);
                    float far = FarOf(v, d);
                    float cover = p.CoverAt(x, z);
                    if (far > 0f)
                    {
                        // the backdrop has no tree data: forest below a tree line, in patches (a painter's shorthand)
                        float line = p.HHi + 120f + 160f * (PanoramaRules.Noise(x / 900f, z / 900f, 41u) - 0.5f);
                        float farCover = (1f - math.smoothstep(line - 80f, line + 80f, hh)) * math.smoothstep(0.35f, 0.6f, PanoramaRules.Noise(x / 380f, z / 380f, 42u));
                        cover = math.lerp(cover, farCover * 0.9f, far);
                    }
                    // T352c: water (PanoramaRules water section): no forest, stand or canopy on it
                    float2 wat = p.F.Water(x, z);
                    float water = p.F.HasW ? PanoramaRules.WaterCover(wat.x) : 0f;
                    float dry = 1f - water;
                    cover *= dry;
                    float stand = far < 1f ? p.StandAt(x, z) * dry : 0f;
                    float canopy = 0f, standShadow = 0f;
                    if (far < 1f && (cover > 0.02f || stand > 0.02f))
                        canopy = Canopy(p, main, x, z, toSun) * dry;
                    if (far < 1f && cover < 0.9f)
                    {
                        float ser = 0.75f + 0.5f * PanoramaRules.Noise(x / 7f, z / 7f, 13u);
                        for (float t = 4f; t <= PanoramaRules.StandShadowM * ser; t += 5f)
                            standShadow = math.max(standShadow, math.smoothstep(0.35f, 0.7f, p.CoverAt(x + toSun.x * t, z + toSun.y * t)) * (1f - 0.35f * t / PanoramaRules.StandShadowM));
                    }
                    r.CanopyPx[i] = canopy;
                    float sparse = PanoramaRules.Sparse(PanoramaRules.Noise(x / 70f, z / 70f, 19u)) * (1f - far) * dry;
                    r.SparsePx[i] = sparse;
                    float wind = 0f, glint = 0f;
                    if (water > 0f)
                        PanoramaRules.WaterStreaks(v, x, z, out wind, out glint);
                    r.SunPx[i] *= 1f - 0.8f * standShadow;
                    var s = new PanoramaRules.Surface
                    {
                        Tone = L.Tone,
                        Lit = L.Lit,
                        Open = L.Open,
                        SlopeDeg = L.SlopeDeg,
                        Bounce = L.Bounce,
                        HeightShare = math.saturate((hh - p.HLo) / range),
                        Cover = cover,
                        Stand = stand,
                        Scallop = PanoramaRules.Noise(x / 12f, z / 12f, 31u) * 0.6f + PanoramaRules.Noise(x / 30f, z / 30f, 32u) * 0.4f,
                        ConiferShare = far < 1f ? p.ConiferShareAt(x, z) : 0f,
                        Groomed = g,
                        Natural = nat,
                        Bowl = bowl,
                        Fog = far > 0f ? math.lerp(FogOf(v, d), FarFogOf(p, v, d, dMax, x, z, hh), far) : FogOf(v, d),
                        FarDepth = FarDepthOf(v, d, dMax),
                        Far = far,
                        Brush = math.lerp(Prepared.BrushAt(u, vv), Prepared.BrushAt(u1, v1), fw),
                        Streak = math.lerp(Prepared.StreakAt(u, vv), Prepared.StreakAt(u1, v1), fw),
                        PxPerM = v.Scale,
                        Canopy = canopy,
                        StandShadow = standShadow,
                        Sparse = sparse,
                        Fine = PanoramaRules.Noise(x / 4f, z / 7f, 4u),
                        Rock = PanoramaRocks.At(ref field, ref depth, ref wx, ref wz, ref wh, i, v, L, toSun, math.max(far, water), Look.Rock),
                        Water = water,
                        WaterOpen = water > 0f ? PanoramaRules.WaterOpenShare(wat) : 0f,
                        WaterDeep = water > 0f ? PanoramaRules.WaterDeepShare(wat.x) : 0f,
                        WindStreak = wind,
                        Glint = glint,
                        WaterFar = water > 0f ? PanoramaRules.WaterFarShare(d, dMax) : 0f,
                    };
                    if (r.WaterPx != null)
                        r.WaterPx[i] = water;
                    img.Set(i, PanoramaRules.GroundColor(s, Look));
                }
        }

        /// <summary>Canopy light at a plan point: the light map blurred over about 60 m, the cover's gradient toward the sun.</summary>
        public static float Canopy(Prepared p, LightGrid main, float x, float z, float2 toSun)
        {
            float b = 0f;
            if (main != null && main.Inside(x, z))
            {
                b = PanoramaRules.Direct(main.At(x, z)) * 0.4f;
                b += PanoramaRules.Direct(main.At(x + 30f, z)) * 0.15f + PanoramaRules.Direct(main.At(x - 30f, z)) * 0.15f;
                b += PanoramaRules.Direct(main.At(x, z + 30f)) * 0.15f + PanoramaRules.Direct(main.At(x, z - 30f)) * 0.15f;
            }
            else
                b = PanoramaRules.ToneFlat;
            float edge = p.ForestAt(x - toSun.x * 24f, z - toSun.y * 24f) - p.ForestAt(x + toSun.x * 24f, z + toSun.y * 24f);
            // stand structure in two octaves: 70 m patches (age, density) inside 200 m ones (species, aspect): a stand larger than a
            // 32 px block at a far zoom still changes value across the slope
            float patch = 0.5f + 1.3f * (0.65f * PanoramaRules.Noise(x / 70f, z / 70f, 19u) + 0.35f * PanoramaRules.Noise(x / 200f, z / 200f, 29u) - 0.5f);
            return PanoramaRules.CanopyLight(b, edge, patch);
        }

        /// <summary>The forest mass shifted up the screen by half a tree height (a stand's top silhouette stands above its ground), with
        /// a serrated top; the ground pass already painted the mass at the stand's footprint.</summary>
        private static void ForestMass(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            var img = new ColorBuf { A = r.Img };
            var ct = new FloatBuf { A = r.CTab };
            float beyond = v.DB + PanoramaRules.KeepM;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    float d = r.Depth[i];
                    if (!PanoramaRules.IsSky(d) && d > beyond)
                        continue;
                    // the ground half a tree height below on the screen (sky pixels above a stand's top too)
                    float dRef = PanoramaRules.IsSky(d) ? v.DB : d;
                    float depth01 = math.saturate((dRef - v.DA) / math.max(v.DB - v.DA, 1f));
                    float dy = 0.5f * PanoramaRules.TreePx(16f, PanoramaRules.Tab(ref ct, v, dRef, false), v.Scale, depth01, 0.3f);
                    int ys = y + (int)math.round(dy);
                    if (ys >= h)
                        continue;
                    int j = ys * w + x;
                    float ds = r.Depth[j];
                    if (PanoramaRules.IsSky(ds) || ds > beyond)
                        continue;
                    float cs = p.CoverAt(r.Wx[j], r.Wz[j]) * (1f - r.GPx[j]) * (1f - p.F.WaterCoverAt(r.Wx[j], r.Wz[j]));   // T352c: none on water
                    cs += (PanoramaRules.Noise(x / 2.3f, y / 1.7f, 17u) - 0.5f) * 0.45f;
                    float a = math.smoothstep(0.50f - Look.StandSoft, 0.55f + Look.StandSoft, cs) * PanoramaRules.FloorAlpha * (1f - PanoramaRules.SparseFloor * r.SparsePx[j]);
                    if (a <= 0f)
                        continue;
                    float3 m = math.lerp(PanoramaRules.ForestMass(r.CanopyPx[j], Look), Look.Haze, FogOf(v, ds));
                    img.Set(i, math.lerp(img.Get(i), m, a));
                }
        }

        private static void ForegroundWash(ViewResult r)
        {
            int w = r.V.Width, h = r.V.Height;
            var img = new ColorBuf { A = r.Img };
            int y0 = (int)(h * 0.6f);
            for (int y = y0; y < h; y++)
                for (int x = 0; x < w; x++)
                    img.Set(y * w + x, PanoramaRules.Foreground(img.Get(y * w + x), x / (float)w, y / (float)h, PanoramaRules.Noise(x / (160f * w / 1024f), 0.5f, 23u), Look));
        }

        /// <summary>Distant ranges in every view: where fewer than SynthNeedShare of the columns show real terrain beyond the resort
        /// above its silhouette, three synthesized ridge layers fill the sky behind it (P0f: far, mid, near; each lower, darker and
        /// more modeled than the one behind it: aerial perspective instead of one haze wall). Each layer is modeled like a range: a lit
        /// and a shade flank per peak split on spurs that run down from the crest, snow gullies near the crest, a short haze band at
        /// its foot (PanoramaRules.SynthRidgeColor). Sky pixels only, so the resort silhouette stays in front; the ridges cover the
        /// clouds' lower edge (clouds never touch the resort).</summary>
        private static void SynthRidges(ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            float beyond = v.DB + PanoramaRules.KeepM;
            var sky = new int[w];
            int cols = 0, real = 0;
            for (int x = 0; x < w; x++)
            {
                int y = 0;
                while (y < h && PanoramaRules.IsSky(r.Depth[y * w + x]))
                    y++;
                sky[x] = y;
                if (y >= h)
                    continue;
                cols++;
                if (r.Depth[y * w + x] > beyond)
                    real++;
            }
            if (cols == 0 || real >= PanoramaRules.SynthNeedShare * cols)
                return;
            var rows = new List<int>();
            for (int x = 0; x < w; x++)
                if (sky[x] < h)
                    rows.Add(sky[x]);
            rows.Sort();
            float baseY = rows[(int)(rows.Count * 0.3f)];
            var img = new ColorBuf { A = r.Img };
            float sunSide = v.SunSign;
            for (int layer = 0; layer < PanoramaRules.SynthLayers; layer++)
            {
                float lt = layer / (PanoramaRules.SynthLayers - 1f);
                float lift = math.lerp(PanoramaRules.SynthFarLift, PanoramaRules.SynthNearLift, lt);
                float amp = math.lerp(PanoramaRules.SynthFarAmp, PanoramaRules.SynthNearAmp, lt);
                uint seed = 61u + (uint)layer;
                for (int x = 0; x < w; x++)
                {
                    float fx = x / (float)w;
                    float n = PanoramaRules.SynthRidgeProfile(fx, layer, seed);
                    float top = baseY - h * (lift + amp * n);
                    float range = math.max(baseY + h * 0.02f - top, 2f);
                    for (int y = math.max(0, (int)math.floor(top)); y < h; y++)
                    {
                        int i = y * w + x;
                        if (!PanoramaRules.IsSky(r.Depth[i]))
                            break;
                        float cover = math.saturate(y + 1f - top);   // anti-aliased top edge
                        float below = (y - top) / range;   // 0 crest .. 1 foot
                        float dw = PanoramaRules.SynthFlankWindow.x + PanoramaRules.SynthFlankWindow.y * below;
                        float slope = (PanoramaRules.SynthRidgeProfile(fx + dw, layer, seed) - PanoramaRules.SynthRidgeProfile(fx - dw, layer, seed)) / (2f * dw) * 0.01f;
                        float3 c = PanoramaRules.SynthRidgeColor(layer, fx, below, -slope * sunSide, seed, Framing == PanoramaFraming.Fitted, Look);
                        img.Set(i, math.lerp(img.Get(i), c, cover));
                    }
                }
            }
            r.SynthRidge = true;
        }

        /// <summary>A thin far band (P0f): where the real terrain beyond the resort shows only as a thin band above its silhouette (under
        /// FarBandThin of the height), the band reads as a flat haze wall. Paint it as the foot of a distant range instead: a crest of
        /// synthesized peaks on the band's top (FarBandPeak of the height at most, sky pixels only above the band) and the range's
        /// modeling over the band (PanoramaRules.SynthRidgeColor, mid layer). Thick real ranges keep their own shading; the weight fades
        /// over the columns between.</summary>
        private const float FarBandThin = 0.045f, FarBandFull = 0.075f, FarBandPeak = 0.04f;

        private static void FarBand(ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            float beyond = v.DB + PanoramaRules.KeepM;
            var first = new int[w];
            var end = new int[w];
            var thin = new float[w];
            for (int x = 0; x < w; x++)
            {
                int y = 0;
                while (y < h && PanoramaRules.IsSky(r.Depth[y * w + x]))
                    y++;
                first[x] = y;
                int e = y;
                while (e < h && !PanoramaRules.IsSky(r.Depth[e * w + x]) && r.Depth[e * w + x] > beyond)
                    e++;
                end[x] = e;
                thin[x] = e > y && e < h ? 1f - math.smoothstep(FarBandThin * h, FarBandFull * h, e - y) : 0f;
            }
            // smooth the weight across columns (no step where a thick range begins)
            int rad = math.max(2, w / 60);
            var wgt = new float[w];
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                int n = 0;
                for (int k = -rad; k <= rad; k++)
                    if (x + k >= 0 && x + k < w)
                    {
                        sum += thin[x + k];
                        n++;
                    }
                wgt[x] = sum / n;
            }
            var img = new ColorBuf { A = r.Img };
            float sunSide = v.SunSign;
            const int layer = 1;   // the mid layer (the near one walls the summit in; iteration 43)
            const uint seed = 71u;
            bool any = false, joined = Framing == PanoramaFraming.Fitted;
            for (int x = 0; x < w; x++)
            {
                if (wgt[x] <= 0.01f || end[x] <= first[x] && !joined)
                    continue;
                any = true;
                float fx = x / (float)w;
                float crest = first[x] - h * FarBandPeak * wgt[x] * PanoramaRules.SynthRidgeProfile(fx, layer, seed);
                float range = math.max(end[x] - crest, 2f);
                for (int y = math.max(0, (int)math.floor(crest)); y < end[x]; y++)
                {
                    int i = y * w + x;
                    bool sky = PanoramaRules.IsSky(r.Depth[i]);
                    if (!sky && r.Depth[i] <= beyond)
                        break;
                    float below = (y - crest) / range * 0.6f;   // the band stays above the foot haze: it must stay darker than the resort snow (LG-4)
                    float dw = PanoramaRules.SynthFlankWindow.x + PanoramaRules.SynthFlankWindow.y * below;
                    float slope = (PanoramaRules.SynthRidgeProfile(fx + dw, layer, seed) - PanoramaRules.SynthRidgeProfile(fx - dw, layer, seed)) / (2f * dw) * 0.01f;
                    float3 c = PanoramaRules.SynthRidgeColor(layer, fx, below, -slope * sunSide, seed, joined, Look);
                    float a = sky ? math.saturate(y + 1f - crest) : 0.85f * wgt[x];
                    img.Set(i, math.lerp(img.Get(i), c, a));
                }
            }
            r.FarBandPainted = any;
        }

        /// <summary>The painted medium over the whole picture (sky included: the paper is one sheet).</summary>
        private static void PaperPass(ViewResult r)
        {
            int w = r.V.Width, h = r.V.Height;
            var img = new ColorBuf { A = r.Img };
            float k = w / 1024f;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    img.Set(y * w + x, PanoramaRules.OnPaper(img.Get(y * w + x), x, y, w, h, k, Look));
        }

        /// <summary>The swath edges (PanoramaRules.SwathEdge) in screen space: the sun's direction on the screen, the coverage toward it.</summary>
        private static void SwathEdges(ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            var img = new ColorBuf { A = r.Img };
            float3 sun = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float2 toSun = math.normalizesafe(new float2(sun.x, sun.z));
            float2 sd = math.normalizesafe(new float2(math.dot(toSun, v.Right), -math.dot(toSun, v.Fwd) * math.sin(v.Phi0)));
            float G(int x, int y) => x < 0 || y < 0 || x >= w || y >= h ? 0f : r.GPx[y * w + x];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (PanoramaRules.IsSky(r.Depth[i]))
                        continue;
                    float gHere = r.GPx[i];
                    float toward = 0f;
                    for (int k = 1; k <= (int)PanoramaRules.BermPx; k++)
                        toward = math.max(toward, G((int)math.round(x + sd.x * k), (int)math.round(y + sd.y * k)) * (1f - (k - 1) / PanoramaRules.BermPx));
                    float g1 = G((int)math.round(x + sd.x), (int)math.round(y + sd.y));
                    if (toward <= 0.01f && gHere <= 0.01f)
                        continue;
                    img.Set(i, PanoramaRules.SwathEdge(img.Get(i), gHere, toward, g1, r.LitPx[i], Look));
                }
        }

        private struct Item
        {
            public float D;
            public int Index;   // >= 0 tree, -1 - k building k, then the stations (PanoItem)
            public float3 S;
        }

        /// <summary>T344 (P3a): the major roads near the base (PanoramaWork.Roads; PanoramaPasses.Road* constants): thin cased lines on the
        /// ground under the trees, faded out toward the top of the picture.</summary>
        private static void Roads(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            var img = new ColorBuf { A = r.Img };
            float kl = (1f + w / 1024f) * 0.5f;
            if (p.S.Roads.Count == 0)
                return;
            // T352b (PanoramaWork.Roads / InkRoads): one inked line per road edge, all casings in one stroke, then all inks
            HFloats line = InkRoads(p, r), mask = HFloats.New();
            mask.Zero(w * h);
            // T356 (PanoramaWork.Lots): the parking lots, then the ribbons (PanoramaPasses.StrokeRoads)
            Lots(p, r, ref img, ref mask, kl);
            HFloats kinds = HFloats.New();
            for (int at = 0; at + 1 < line.Count; at += 2 + PanoramaRules.InkStride * (int)line.Get(at + 1))
                kinds.Add(p.S.Roads[(int)line.Get(at)].Kind);
            PanoramaPasses.StrokeRoads(ref img, ref mask, w, h, ref line, ref kinds, kl);
            // T356 fix round (M4): the corridor for the tree strokes (PanoramaWork.Roads)
            PanoramaPasses.RoadCorridor(ref mask, w, h, ref line, kl);
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            Field f = p.F;
            HFloats roads = RoadRecords(p.S);
            for (int i = 0; i + PanoramaPlaces.PlaceStride <= p.S.Places.Count; i += PanoramaPlaces.PlaceStride)
                if (LotPainted(p, r, i, kl, ref roads, out PanoramaRoads.Lot lot, out _))
                    PanoramaPasses.LotCover(ref mask, ref ft, ref ct, ref f, v, lot);
            r.RoadKeep = mask;
        }

        /// <summary>T356 fix round (PanoramaWork.LotPainted): the lot at Places offset i, grown to its least picture size; false when hidden,
        /// under a painted building or faded out.</summary>
        private static bool LotPainted(Prepared p, ViewResult r, int i, float kl, ref HFloats roads, out PanoramaRoads.Lot lot, out float fade)
        {
            lot = default;
            fade = 0f;
            if ((int)p.S.Places[i] != PanoramaPlaces.KindParking)
                return false;
            PanoramaRules.View v = r.V;
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            Field f = p.F;
            float2 pt = new float2(p.S.Places[i + 1], p.S.Places[i + 2]);
            lot = PanoramaRoads.LotBox(pt, (int)p.S.Places[i + 4], ref roads);
            lot = PanoramaPasses.LotSized(ref ft, ref ct, ref f, v, lot, kl);
            float3 s = PanoramaRules.Project(ref ft, ref ct, v, lot.C.x, lot.C.y, f.Height(lot.C.x, lot.C.y) + 0.3f);
            if (!PointVisible(r, s))
                return false;
            for (int b = 0; b < p.S.Buildings.Count && b < p.BuildingK.Length; b++)
            {
                BuildingIn bi = p.S.Buildings[b];
                if (PanoramaRoads.UnderRoof(pt, bi.X, bi.Z, bi.W, bi.D, bi.AngleDeg, p.BuildingK[b]) || PanoramaRoads.UnderRoof(lot.C, bi.X, bi.Z, bi.W, bi.D, bi.AngleDeg, p.BuildingK[b]))
                    return false;
            }
            float best = float.MaxValue;
            foreach (LiftIn l in p.S.Lifts)
                best = math.min(best, math.distancesq(l.Base, lot.C));
            foreach (BuildingIn b in p.S.Buildings)
                if (b.Kind == "lodge")
                    best = math.min(best, math.distancesq(new float2(b.X, b.Z), lot.C));
            fade = PanoramaRoads.FadeK(best < float.MaxValue ? math.sqrt(best) : 1e9f);
            return fade > 0.02f;
        }

        /// <summary>T356 (PanoramaWork.Lots): each parking place as a paved patch (PanoramaRoads.LotBox, PanoramaPasses.PaintLot).</summary>
        private static void Lots(Prepared p, ViewResult r, ref ColorBuf img, ref HFloats mask, float kl)
        {
            PanoramaRules.View v = r.V;
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            HFloats roads = RoadRecords(p.S), scratch = HFloats.New();
            Field f = p.F;
            for (int i = 0; i + PanoramaPlaces.PlaceStride <= p.S.Places.Count; i += PanoramaPlaces.PlaceStride)
                if (LotPainted(p, r, i, kl, ref roads, out PanoramaRoads.Lot lot, out float fade))
                    PanoramaPasses.PaintLot(ref img, ref mask, ref ft, ref ct, ref f, v, lot, fade, kl, ref scratch);
        }

        /// <summary>T352b (PanoramaWork.InkRoads): every road edge's inked line (records: road index, count, then count x (x, y, k, width);
        /// k the fade, -1 hidden or in a tunnel).</summary>
        internal static HFloats InkRoads(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            float kl = (1f + w / 1024f) * 0.5f;
            HFloats line = HFloats.New(), raw = HFloats.New();
            // T352d: the fade by the distance from the resort's anchors (lift bases, then lodges), as PanoramaWork.InkRoads
            var anchors = new List<float2>();
            foreach (LiftIn l in p.S.Lifts)
                anchors.Add(l.Base);
            foreach (BuildingIn b in p.S.Buildings)
                if (b.Kind == "lodge")
                    anchors.Add(new float2(b.X, b.Z));
            // T356 fix round (M5): the free ends (PanoramaRoads.EndFlags), as PanoramaWork.InkRoads
            HFloats recs = RoadRecords(p.S), flags = HFloats.New();
            PanoramaRoads.EndFlags(ref recs, ref flags, 0);
            for (int ri = 0; ri < p.S.Roads.Count; ri++)
            {
                RoadIn rd = p.S.Roads[ri];
                raw.Clear();
                foreach (float3 q in rd.Pts)
                {
                    float g = p.F.Height(q.x, q.z), hh = math.max(q.y, g) + 0.3f;
                    float3 s = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.z, hh);
                    bool ok = q.y > g - PanoramaPasses.RoadTunnelM && PointVisible(r, s);
                    float3 s2 = PanoramaRules.Project(ref ft, ref ct, v, q.x + v.Right.x * rd.WidthM, q.z + v.Right.y * rd.WidthM, hh);
                    float px = (math.clamp(math.distance(s.xy, s2.xy) * PanoramaPasses.RoadPxPerM, PanoramaPasses.RoadMinPx, PanoramaPasses.RoadMaxPx)
                                + (rd.Highway ? PanoramaPasses.RoadHighwayPx : 0f)) * kl;
                    raw.Add(s.x);
                    raw.Add(s.y);
                    float best = float.MaxValue;
                    foreach (float2 a in anchors)
                        best = math.min(best, math.distancesq(a, new float2(q.x, q.z)));
                    raw.Add(ok ? PanoramaRoads.FadeK(best < float.MaxValue ? math.sqrt(best) : 1e9f) : -1f);
                    raw.Add(px);
                }
                int head = line.Count;
                line.Add(ri);
                line.Add(0f);
                line.Set(head + 1, PanoramaPasses.InkLine(ref raw, 0, rd.Pts.Length, ref line, PanoramaPasses.InkStepKl * kl, PanoramaPasses.InkSigmaPx(kl)));
                PanoramaPasses.TaperEnds(ref line, head + 2, (int)line.Get(head + 1), flags.Get(6 * ri + 4) > 0.5f, flags.Get(6 * ri + 5) > 0.5f, PanoramaPasses.RoadTaperKl * kl);
            }
            return line;
        }

        /// <summary>Foreground framing (the genre's repoussoir): one conifer group in each bottom corner, anchored below the frame's
        /// bottom edge (and a third group between, where the ground is free), the trees FgTreeScale x the mid-ground size and in their darkest keys, no cast shadows: they frame the view
        /// and overlap the edge instead of floating on the snow. A group is 3-4 clumps of 5-11 trees, spread across the view. Never on a
        /// trail, a lift line or a building. View-only: appended to p.Trees for Strokes and removed after. Returns the count.</summary>
        private static int ForegroundGroups(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height;
            float MedianHeight(bool broadleaf)
            {
                var hs = new List<float>();
                foreach (TreeRow t in p.Trees)
                    if (t.Broadleaf == broadleaf && t.State != PanoramaRules.DeadState && !t.Fg)
                        hs.Add(t.HeightM);
                hs.Sort();
                return hs.Count > 0 ? hs[hs.Count / 2] : 18f;
            }
            float hCon = MedianHeight(false), hBroad = MedianHeight(true);
            List<float4> boxes = BuildingBoxes(p, r);
            float across = PanoramaRules.FgGroupScreen * w / math.max(v.Scale, 1e-3f);   // m across the view per group half width
            int added = 0, y = (int)(h * PanoramaRules.FgRow);
            for (int side = 0; side < 3; side++)
            {
                // the candidate nearest the corner whose surroundings are free
                float2 anchor = default;
                bool found = false, broad = false;
                for (int k = 0; k < 12 && !found; k++)
                {
                    float fx = 0.03f + 0.025f * k;
                    int x = (int)((side == 0 ? fx : side == 1 ? 1f - fx : 0.27f + 0.04f * k) * w);
                    int i = y * w + x;
                    if (PanoramaRules.IsSky(r.Depth[i]))
                        continue;
                    float2 c = new float2(r.Wx[i], r.Wz[i]) - v.Fwd * PanoramaRules.FgBelowM;
                    if (!FgFree(p, c, 20f))
                        continue;
                    // never a frame group where the game has no trees nearby; its kind is the nearby trees' kind
                    if (GameTreesNear(p, c, FgNearM, false) >= FgNearNeed)
                        broad = false;
                    else if (GameTreesNear(p, c, FgNearM, true) >= FgNearNeed)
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
                    // the clumps nearer the corner stand closer to the viewer (lower), so the group slopes into the frame
                    float toward = side == 0 ? -u : side == 1 ? u : 0f;
                    float2 cc = anchor + v.Right * (u * across) - v.Fwd * (toward * PanoramaRules.FgBelowM * 0.6f) + v.Fwd * dv;
                    if (GameTreesNear(p, cc, FgNearM, broad) < FgNearNeed || CoversBuilding(p, r, boxes, cc, hMed))
                        continue;   // a frame clump never hides a building or a station on screen
                    // a clump has its own age: one clump of young trees, one of old ones; inside it a few big trees and many smaller
                    float clumpMul = 0.72f + 0.5f * PanoramaRules.Hash01(cs * 43u + 5u);
                    int n = broad ? 3 + (int)(PanoramaRules.Hash01(cs * 41u + 3u) * 3.99f) : 5 + (int)(PanoramaRules.Hash01(cs * 41u + 3u) * 6.99f);
                    for (int k = 0; k < n; k++)
                    {
                        uint s2 = cs * 16u + (uint)k;
                        float a = PanoramaRules.Hash01(s2 * 131u + 7u) * 2f * math.PI, rr = PanoramaRules.FgClumpM * math.sqrt(PanoramaRules.Hash01(s2 * 197u + 11u));
                        float2 q = cc + new float2(math.cos(a), math.sin(a)) * rr;
                        if (q.x < p.S.Main.MinX || q.y < p.S.Main.MinZ || q.x > p.S.Main.MaxX || q.y > p.S.Main.MaxZ || !FgFree(p, q, 4f))
                            continue;
                        float hj = hMed * clumpMul * (0.5f + 0.85f * math.pow(PanoramaRules.Hash01(s2 * 271u + 13u), 1.6f));
                        p.Trees.Add(new TreeRow { X = q.x, Z = q.y, Y = p.F.Height(q.x, q.y), HeightM = hj, CrownW = hj * 0.4f, State = 2, Broadleaf = broad, Fg = true });
                        added++;
                    }
                }
            }
            r.FgTrees = added;
            r.FgRows.Clear();
            r.FgRows.AddRange(p.Trees.GetRange(p.Trees.Count - added, added));
            return added;
        }

        /// <summary>A frame tree's stroke height: the mid-ground size x FgTreeScale without the mid-ground cap (the cap would flatten
        /// the size spread inside a group), capped at 1.4 x the capped size.</summary>
        private static float FgPx(TreeRow t, float upPerM, float scale) =>
            math.clamp(t.HeightM * PanoramaRules.TreeScale * upPerM * scale, PanoramaRules.TreeMinPx, PanoramaRules.TreeMaxPx * 1.4f) * PanoramaRules.FgTreeScale
            * (t.Broadleaf ? FgBareScale : 1f);

        /// <summary>A bare frame tree is drawn this much larger than a conifer frame tree of its height (an open crown reads small).</summary>
        private const float FgBareScale = 2.2f;

        /// <summary>A frame clump at c (its trees up to 1.5 x hMed tall) would overlap a building or station box on screen.</summary>
        private static bool CoversBuilding(Prepared p, ViewResult r, List<float4> boxes, float2 c, float hMed)
        {
            PanoramaRules.View v = r.V;
            var ct = new FloatBuf { A = r.CTab };
            var ft = new FloatBuf { A = r.FTab };
            float3 sc = PanoramaRules.Project(ref ft, ref ct, v, c.x, c.y, p.F.Height(c.x, c.y));
            float upPerM = PanoramaRules.Tab(ref ct, v, sc.z, false);
            float tall = FgPx(new TreeRow { HeightM = hMed * 1.5f }, upPerM, v.Scale), half = PanoramaRules.FgClumpM * v.Scale + 0.4f * tall;
            foreach (float4 b in boxes)
                if (b.z > sc.x - half - 12f && b.x < sc.x + half + 12f && b.w > sc.y - tall - 12f && b.y < sc.y + 12f)
                    return true;
            return false;
        }

        /// <summary>Frame groups only where the game has trees: at least FgNearNeed live game trees of the group's kind within FgNearM (m).
        /// The kind follows the ground: conifers where the game has conifers, else bare broadleaves where it has broadleaves.</summary>
        private const float FgNearM = 220f;
        private const int FgNearNeed = 3;

        private static int GameTreesNear(Prepared p, float2 c, float radius, bool broadleaf)
        {
            int n = 0;
            float r2 = radius * radius;
            foreach (TreeRow t in p.Trees)
                if (!t.Fg && t.Broadleaf == broadleaf && t.State != PanoramaRules.DeadState && math.distancesq(new float2(t.X, t.Z), c) < r2 && ++n >= FgNearNeed)
                    break;
            return n;
        }

        /// <summary>No trail, lift line, station or building within <paramref name="clear"/> m of c, and open snow.</summary>
        private static bool FgFree(Prepared p, float2 c, float clear)
        {
            if (p.ForestAt(c.x, c.y) > 0.5f)
                return false;
            if (p.F.WaterCoverAt(c.x, c.y) > PanoramaPasses.WaterNoFillerCover)
                return false;   // T352c: no frame group on water
            for (int k = 0; k < 9; k++)
            {
                float2 q = k == 0 ? c : c + new float2(math.cos(k * 0.785f), math.sin(k * 0.785f)) * clear;
                p.TrailAt(q.x, q.y, out float g, out float nat, out float bowl, out _);
                if (g + nat + bowl > 0.02f)
                    return false;
            }
            foreach (LiftIn l in p.S.Lifts)
                if (TrailMapRules.DistanceToSegment(c, l.Base, l.Top) < clear + 10f)
                    return false;
            foreach (BuildingIn b in p.S.Buildings)
                if (math.distance(c, new float2(b.X, b.Z)) < clear + 30f)
                    return false;
            return true;
        }

        /// <summary>Where a tree is drawn: broadleaves move up to BroadleafJitterM by hash (the game's placement rows must not show).</summary>
        private static float2 TreePos(TreeRow t, int i)
        {
            if (!t.Broadleaf)
                return new float2(t.X, t.Z);
            float2 j = new float2(PanoramaRules.Hash01((uint)i * 613u + 29u), PanoramaRules.Hash01((uint)i * 887u + 41u)) - 0.5f;
            return new float2(t.X, t.Z) + j * 2f * PanoramaRules.BroadleafJitterM;
        }

        /// <summary>Lone conifers clump (P0f, critique 8): a live conifer on open snow (cover under LoneCover) with no other live conifer
        /// within LoneClumpM is a true single. Half the singles are dropped and the rest drawn at LoneSingleScale; every open-snow conifer
        /// varies its size by +-LoneSizeVar (the floor size made them one size, like confetti).</summary>
        private const float LoneCover = 0.2f, LoneClumpM = 25f, LoneSingleDrop = 0.5f, LoneSingleScale = 0.75f, LoneSizeVar = 0.35f;

        private static bool[] LoneSingles(Prepared p)
        {
            if (p.LoneSingle != null)
                return p.LoneSingle;
            var grid = new Dictionary<long, List<int>>();
            long Key(float x, float z) => ((long)math.floor(x / LoneClumpM) << 32) ^ (uint)(int)math.floor(z / LoneClumpM);
            for (int i = 0; i < p.Trees.Count; i++)
            {
                TreeRow t = p.Trees[i];
                if (t.Fg || t.Broadleaf || t.State == PanoramaRules.DeadState)
                    continue;
                long k = Key(t.X, t.Z);
                if (!grid.TryGetValue(k, out List<int> l))
                    grid[k] = l = new List<int>();
                l.Add(i);
            }
            var single = new bool[p.Trees.Count];
            for (int i = 0; i < p.Trees.Count; i++)
            {
                TreeRow t = p.Trees[i];
                if (t.Fg || t.Broadleaf || t.State == PanoramaRules.DeadState || p.CoverAt(t.X, t.Z) >= LoneCover)
                    continue;
                bool near = false;
                for (int dx = -1; dx <= 1 && !near; dx++)
                    for (int dz = -1; dz <= 1 && !near; dz++)
                        if (grid.TryGetValue(Key(t.X + dx * LoneClumpM, t.Z + dz * LoneClumpM), out List<int> l))
                            foreach (int j in l)
                                if (j != i && math.distancesq(new float2(p.Trees[j].X, p.Trees[j].Z), new float2(t.X, t.Z)) < LoneClumpM * LoneClumpM)
                                {
                                    near = true;
                                    break;
                                }
                single[i] = !near;
            }
            return p.LoneSingle = single;
        }

        /// <summary>The open-snow conifer size factor: 0 = not drawn (a dropped single), else the size multiplier.</summary>
        private static float LoneFactor(Prepared p, TreeRow t, int i, float cover)
        {
            if (t.Fg || t.Broadleaf || cover >= LoneCover)
                return 1f;
            bool[] single = LoneSingles(p);
            float var = 1f + LoneSizeVar * (PanoramaRules.Hash01((uint)i * 193u + 61u) * 2f - 1f);
            if (i < single.Length && single[i])
                return PanoramaRules.Hash01((uint)i * 211u + 67u) < LoneSingleDrop ? 0f : var * LoneSingleScale;
            return var;
        }

        /// <summary>A broadleaf is drawn: inside a stand BroadleafDrawShare of them, alone LoneKeep (by hash).</summary>
        private static bool BroadleafDrawn(Prepared p, TreeRow t, int i) =>
            PanoramaRules.Hash01((uint)i * 53u + 3u) < (p.StandAt(t.X, t.Z) >= PanoramaRules.StandWashFrom ? PanoramaRules.BroadleafDrawShare : PanoramaRules.LoneKeep);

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
                float2 tp = TreePos(t, i);
                if (f.WaterCoverAt(tp.x, tp.y) > PanoramaPasses.WaterNoObjectCover)
                    continue;   // T352c: no tree on water
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, tp.x, tp.y, t.Broadleaf ? p.F.Height(tp.x, tp.y) : t.Y);
                if (s.x < -20f || s.x > w + 20f || s.y < 0f || s.y > h + (t.Fg ? 0.3f * h : 30f))
                    continue;
                if (s.y <= h && !PointVisible(r, s))
                    continue;
                if (r.RoadKeep.G != null && r.RoadKeep.Count == w * h && s.x >= 0f && s.y >= 0f && s.x < w && s.y < h && r.RoadKeep.Get((int)s.y * w + (int)s.x) > 0.5f)
                    continue;   // T356 fix round (M4): no tree on a road ribbon or a lot (PanoramaWork.Strokes)
                items.Add(new Item { D = s.z, Index = i, S = s });
            }
            r.RoadKeep = default;
            for (int b = 0; b < p.S.Buildings.Count; b++)
            {
                BuildingIn bi = p.S.Buildings[b];
                if (f.WaterCoverAt(bi.X, bi.Z) > PanoramaPasses.WaterNoObjectCover)
                    continue;   // T352c: no building on water
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, bi.X, bi.Z, f.Height(bi.X, bi.Z));
                if (PointVisible(r, s))
                    items.Add(new Item { D = s.z, Index = -1 - b, S = s });
            }
            for (int k = 0; k < p.Stations.Count; k++)
            {
                Station st = p.Stations[k];
                float3 s = PanoramaRules.Project(ref ft, ref ct, v, st.P.x, st.P.y, f.Height(st.P.x, st.P.y));
                if (PointVisible(r, s))
                    items.Add(new Item { D = s.z, Index = -1 - p.S.Buildings.Count - k, S = s });
            }
            // back to front, ties by index (a stable order: the same picture every build)
            items.Sort((a, b) => a.D != b.D ? b.D.CompareTo(a.D) : a.Index.CompareTo(b.Index));
            float3 sun = PanoramaRules.SunDir(v.AzDeg, v.SunSign);
            float2 toSun = math.normalizesafe(new float2(sun.x, sun.z));
            float2 shadowDir = -math.normalizesafe(new float2(sun.x, sun.z));
            float shadowPerM = 1f / math.tan(math.radians(PanoramaRules.SunAltDeg));
            float sunSide = math.dot(new float2(sun.x, sun.z), v.Right) < 0f ? -1f : 1f;
            float range = p.HHi - p.HLo;
            // pass 0: base pads and building shadows on the snow
            foreach (Item it in items)
            {
                if (it.Index >= 0)
                    continue;
                int sk = -1 - it.Index - p.S.Buildings.Count;
                bool isB = sk < 0;
                if (isB && p.S.Buildings[-1 - it.Index].Shape != PanoramaShapes.House)
                    continue;
                float2 c = isB ? new float2(p.S.Buildings[-1 - it.Index].X, p.S.Buildings[-1 - it.Index].Z) : p.Stations[sk].P;
                float ang = isB ? p.S.Buildings[-1 - it.Index].AngleDeg : p.Stations[sk].AngDeg;
                float3 dm = isB ? Dims(p, -1 - it.Index) : StationDims;
                float g = f.Height(c.x, c.y), fog = FogOf(v, it.D);
                PanoramaRules.PaintBuildingPad(ref img, ref ft, ref ct, v, c.x, c.y, g, dm.x, dm.y, ang, fog);
            }
            foreach (Item it in items)
            {
                if (it.Index >= 0)
                    continue;
                int sk = -1 - it.Index - p.S.Buildings.Count;
                bool isB = sk < 0;
                if (isB && p.S.Buildings[-1 - it.Index].Shape != PanoramaShapes.House)
                    continue;
                float2 c = isB ? new float2(p.S.Buildings[-1 - it.Index].X, p.S.Buildings[-1 - it.Index].Z) : p.Stations[sk].P;
                float ang = isB ? p.S.Buildings[-1 - it.Index].AngleDeg : p.Stations[sk].AngDeg;
                float3 dm = isB ? Dims(p, -1 - it.Index) : StationDims;
                float g = f.Height(c.x, c.y), fog = FogOf(v, it.D);
                float meanH = dm.z + 0.5f * math.min(dm.x, dm.y) * 0.42f;
                PanoramaRules.PaintBuildingShadow(ref img, ref ft, ref ct, v, c.x, c.y, g, dm.x, dm.y, meanH, ang, sun, fog);
            }
            // pass 1: the tree shadows on the snow (painted before the trees)
            foreach (Item it in items)
            {
                if (it.Index < 0)
                    continue;
                TreeRow t = p.Trees[it.Index];
                if (t.State == PanoramaRules.DeadState)
                    continue;   // a bare snag's shadow is a hairline
                float upPerM = PanoramaRules.Tab(ref ct, v, it.D, false);
                if (t.Fg)
                {
                    // the frame's ground contact: a soft cool pool under each tree, pushed to the shadow side; a clump's pools merge
                    float fgHp = FgPx(t, upPerM, v.Scale);
                    float prx = fgHp * (t.Broadleaf ? 0.3f : 0.55f);
                    PanoramaRules.PaintContactPool(ref img, w, h, it.S.x - sunSide * prx * 0.45f, it.S.y + prx * 0.06f, prx, prx * 0.3f, 0.75f);
                    continue;
                }
                float depth01 = math.saturate((it.D - v.DA) / math.max(v.DB - v.DA, 1f));
                float share = math.saturate((t.Y - p.HLo) / range);
                float cT = p.CoverAt(t.X, t.Z);
                if (cT >= 0.6f)
                    continue;   // inside a stand the stand shadow carries it
                float lone = LoneFactor(p, t, it.Index, cT);
                if (lone <= 0f)
                    continue;
                float hp = PanoramaRules.TreePx(t.HeightM, upPerM, v.Scale, depth01, share) * PanoramaRules.SizeMul((uint)it.Index) * PanoramaRules.EdgeBoost * lone;
                float trueM = hp / math.max(upPerM * v.Scale, 1e-3f);   // the stroke's height in world m
                float2 tip = new float2(t.X, t.Z) + shadowDir * trueM * shadowPerM * (cT < 0.25f ? 1f : 0.6f);
                float3 st = PanoramaRules.Project(ref ft, ref ct, v, tip.x, tip.y, f.Height(tip.x, tip.y));
                float fog = FogOf(v, it.D);
                if (t.Broadleaf && (p.StandAt(t.X, t.Z) >= PanoramaRules.StandWashFrom || !BroadleafDrawn(p, t, it.Index)))
                    continue;   // a stand's trees share the wash (no per-tree shadows); an undrawn lone tree casts none
                float sw = t.Broadleaf ? 1.2f : math.max(hp * 0.45f, 3f);
                PanoramaRules.PaintTreeShadow(ref img, w, h, it.S.x, it.S.y, st.x, st.y, sw, (t.Broadleaf ? 0.3f : 0.85f) * (1f - fog), Look);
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
                    float cT = p.CoverAt(t.X, t.Z);
                    float interior = cT > PanoramaRules.InteriorCover ? 1f : 0f;
                    float skip = Look.Skip + PanoramaRules.SparseSkip * PanoramaRules.Sparse(PanoramaRules.Noise(t.X / 70f, t.Z / 70f, 19u));
                    if (interior > 0f && PanoramaRules.Hash01((uint)it.Index * 71u + 9u) < skip)
                    {
                        r.TreesSkipped++;
                        continue;
                    }
                    float lone = LoneFactor(p, t, it.Index, cT);
                    if (lone <= 0f)
                        continue;
                    float hp = PanoramaRules.TreePx(t.HeightM, upPerM, v.Scale, depth01, share) * PanoramaRules.SizeMul((uint)it.Index) * (cT < 0.6f ? PanoramaRules.EdgeBoost : 1f) * lone;
                    float stand = p.StandAt(t.X, t.Z);
                    if (t.State == PanoramaRules.DeadState)
                    {
                        if (stand >= PanoramaRules.SnagFromStand && PanoramaRules.Hash01((uint)it.Index * 37u + 5u) < PanoramaRules.DeadKeep)
                            PanoramaRules.PaintSnag(ref img, w, h, it.S.x, it.S.y + 0.5f, hp, sunSide, fog, Look.Haze, (uint)it.Index);
                        continue;
                    }
                    if (t.Fg)
                    {
                        float fgHp = FgPx(t, upPerM, v.Scale);
                        if (t.Broadleaf)
                            PanoramaRules.PaintBareTree(ref img, w, h, it.S.x, it.S.y + 0.5f, fgHp, (uint)it.Index);
                        else
                            PanoramaRules.PaintConifer(ref img, w, h, it.S.x, it.S.y + 0.5f, fgHp, sunSide, 0f, PanoramaRules.FgLight, 0f, 0f, (uint)it.Index, Look);
                        PanoramaRules.PaintSnowBank(ref img, w, h, it.S.x, it.S.y + 0.5f, fgHp * (t.Broadleaf ? 0.3f : 0.85f), sunSide, (uint)it.Index, Look);
                    }
                    else if (t.Broadleaf)
                    {
                        if (!BroadleafDrawn(p, t, it.Index))
                            continue;
                        PanoramaRules.PaintFan(ref img, w, h, it.S.x, it.S.y + 0.5f, hp * (stand < PanoramaRules.LoneStand ? PanoramaRules.LoneScale : 1f), fog, Look.Haze, (uint)it.Index);
                        r.BroadleafPts.Add(TreePos(t, it.Index));
                    }
                    else
                        PanoramaRules.PaintConifer(ref img, w, h, it.S.x, it.S.y + 0.5f, hp, sunSide, share, Canopy(p, light, t.X, t.Z, toSun), interior, fog, (uint)it.Index, Look);
                    drawn++;
                }
                else if (-1 - it.Index < p.S.Buildings.Count)
                {
                    BuildingIn b = p.S.Buildings[-1 - it.Index];
                    float3 dm = Dims(p, -1 - it.Index);
                    if (b.Shape != PanoramaShapes.House)
                        PanoramaShapes.Paint(ref img, ref ft, ref ct, v, b.Shape, b.X, b.Z, f.Height(b.X, b.Z), dm.z, fog, (uint)(-it.Index), Look);
                    else
                        PanoramaRules.PaintBuilding(ref img, ref ft, ref ct, v, b.X, b.Z, f.Height(b.X, b.Z), dm.x, dm.y, dm.z, b.AngleDeg, sun, fog, (uint)(-it.Index));
                }
                else
                {
                    int k = -1 - it.Index - p.S.Buildings.Count;
                    Station st = p.Stations[k];
                    float3 dm = StationDims;
                    PanoramaRules.PaintBuilding(ref img, ref ft, ref ct, v, st.P.x, st.P.y, f.Height(st.P.x, st.P.y), dm.x, dm.y, dm.z, st.AngDeg, sun, fog, (uint)(1000 + k));
                }
            }
            r.TreesDrawn = drawn;
        }

        /// <summary>A lift's supports base to top: the two station ends (rope at StationRopeM over the ground) and the towers between
        /// (TowerM, capped at TowerCapPx per 1024 px), sorted along the line. The painting draws tower stubs at these points, the label
        /// layer draws the one lift line through their tops, so the two always coincide.</summary>
        public static List<(float2 P, float G, float Top, bool Tower)> Supports(Prepared p, ViewResult r, int l)
        {
            PanoramaRules.View v = r.V;
            var ct = new FloatBuf { A = r.CTab };
            var ft = new FloatBuf { A = r.FTab };
            Field f = p.F;
            float capPx = PanoramaRules.TowerCapPx * v.Width / 1024f;
            LiftIn lift = p.S.Lifts[l];
            float2 dir = math.normalizesafe(lift.Top - lift.Base);
            float2 a = lift.Base - dir * Prepared.StationOffsetM * 0.4f, b = lift.Top + dir * Prepared.StationOffsetM * 0.4f;
            float len = math.max(math.distance(a, b), 1f);
            var list = new List<(float T, (float2 P, float G, float Top, bool Tower) S)>
            {
                (0f, (a, f.Height(a.x, a.y), f.Height(a.x, a.y) + StationRopeM, false)),
                (1f, (b, f.Height(b.x, b.y), f.Height(b.x, b.y) + StationRopeM, false)),
            };
            foreach (float2 tw in p.Towers[l])
            {
                float t = math.dot(tw - a, b - a) / (len * len);
                if (t <= 0.01f || t >= 0.99f)
                    continue;   // an end node at a station
                float g = f.Height(tw.x, tw.y);
                float3 sg = PanoramaRules.Project(ref ft, ref ct, v, tw.x, tw.y, g);
                float pxPerM = math.max(PanoramaRules.Tab(ref ct, v, sg.z, false) * v.Scale, 1e-3f);
                list.Add((t, (tw, g, g + math.min(PanoramaRules.TowerM, capPx / pxPerM), true)));
            }
            list.Sort((x, y) => x.T.CompareTo(y.T));
            var res = new List<(float2 P, float G, float Top, bool Tower)>(list.Count);
            foreach (var e in list)
                res.Add(e.S);
            return res;
        }

        public const float StationRopeM = 9f;

        /// <summary>Lift towers in the painting: a steel stub per tower (the rope and the readable lift line are the label layer's, drawn
        /// once through the same tower tops).</summary>
        private static void LiftLines(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            var img = new ColorBuf { A = r.Img };
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            for (int l = 0; l < p.S.Lifts.Count; l++)
                foreach (var sp in Supports(p, r, l))
                {
                    if (!sp.Tower || p.S.Lifts[l].Shows == PanoramaParts.LiftPale)
                        continue;
                    float3 b0 = PanoramaRules.Project(ref ft, ref ct, v, sp.P.x, sp.P.y, sp.G), b1 = PanoramaRules.Project(ref ft, ref ct, v, sp.P.x, sp.P.y, sp.Top);
                    if (!PointVisible(r, b0))
                        continue;
                    float3 col = math.lerp(PanoramaRules.LiftSteel, Look.Haze, FogOf(v, b0.z));
                    PanoramaRules.PaintLine(ref img, v.Width, v.Height, b0.xy, b1.xy, col, 1.2f, 0.9f);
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
