// Pure rules of the painted panorama trail map (1.1 spike P0, docs research 1.1 PANORAMA-MAP-RESEARCH section 2.2 approach (a)).
// A software oblique renderer: every pass is a scalar kernel over caller-owned buffers (struct generics, as TrailMapRules.IFloatGrid),
// so the P1 Burst jobs call the same code the test host tests/PanoramaBatch calls on float[] arrays. Not wired to any system yet.
// Passes (one Burst job each in P1):
// 1. View + tables: azimuth frame (forward = view direction, right = screen right), the progressive pitch phi(d) (steep in front, flat
//    at the back of the resort, near flat beyond), screen up = F(d) + K(d) cos(phi(d)) (h - HRef) with F(d) = integral of sin(phi).
//    Parallel along the lateral axis (no vanishing point). Beyond the resort the vertical scale eases to KFar (the backdrop bend).
// 2. Light map in world space (LightCell): normal from a pre-blurred span, Lambert from the view-relative sun, heightmap ambient
//    occlusion, a soft cast shadow (a march toward the sun), the bounce light a shadowed face gets from the lit snow it faces.
// 3. March (MarchColumn): one screen column front to back with a y-buffer (voxel-space scan): occlusion for free, one world position and
//    depth per pixel (labels, hover and visibility read it).
// 4. Shade (GroundColor, SkyColor): the painted snow ramp (warm lit, blue shadow lifted by reflected light, soft posterized washes),
//    forest floor under the canopy, groomed / natural / bowl snow, rock on steep faces, aerial perspective by depth.
// 5. Strokes back to front (PaintTreeShadow, PaintConifer, PaintBroadleaf, PaintBuilding, PaintLine): one ragged stroke per tree, its
//    blue shadow across the slope first; small painted buildings (walls, snow roof, warm windows); lift ropes and towers.
// 6. View choice (AzimuthScore): visible trail length, every trail counts, a bonus for looking uphill.
// Palette: first principles only (documented per constant), never sampled from any painted map.
// Pure: Unity.Mathematics only. Burst-safe: no managed allocation, no exceptions, no virtual calls (struct generic constraints).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaRules
    {
        // ---- buffers ------------------------------------------------------------------------------------------------------------------

        /// <summary>World height (m, the game's y) at any plan point: the caller samples its grids (bilinear) and falls back outside them.</summary>
        public interface IHeightField
        {
            float Height(float x, float z);
        }

        /// <summary>An RGB float image (display sRGB, 0..255), row 0 at the top. A NativeArray in P1, a float[] in PanoramaBatch.</summary>
        public interface IColorBuffer
        {
            float3 Get(int i);
            void Set(int i, float3 c);
        }

        // ---- view constants -------------------------------------------------------------------------------------------------------------

        /// <summary>Progressive pitch (degrees below horizontal): steep in front (the base reads like a plan), flatter at the back (the
        /// summit and the sky read like a view), near flat beyond (the far range as a silhouette). Research section 1.2: 45 / 22 / 5.</summary>
        public const float PhiFrontDeg = 48f, PhiBackDeg = 24f, PhiFarDeg = 4f;

        /// <summary>Vertical exaggeration inside the resort (research 1.2: 1.2 to 1.5) and the depth over which the pitch flattens beyond it.</summary>
        public const float Exaggeration = 1.35f, BackRampM = 700f;

        /// <summary>Past the back ramp the pitch decays toward 0 over FarDecayM (e-folding): the far ground converges to a horizon, as in a
        /// perspective view, instead of climbing the frame forever (a pure parallel projection has no horizon).</summary>
        public const float FarDecayM = 900f;

        /// <summary>Depth past the resort's back edge that keeps the resort's vertical scale (the summit above the top station is not bent).</summary>
        public const float KeepM = 300f;

        /// <summary>Depth table step (m).</summary>
        public const float TableStepM = 2f;

        /// <summary>March step in pixels of screen height per sample (under 1 px: no gaps), and its clamps in m.</summary>
        public const float MarchPx = 0.6f, MarchMinM = 0.6f, MarchMaxM = 60f;

        // ---- light constants -----------------------------------------------------------------------------------------------------------

        /// <summary>Sun, view-relative: from the left of the view axis (negative = left) and its height. Mid-day light across the slopes:
        /// a side light shows every face's relief and throws tree shadows across the fall line, where they read as steepness.</summary>
        public const float SunRelDeg = -72f, SunAltDeg = 34f;

        /// <summary>The tone of flat lit snow (0 core shadow .. 1 full sun) and the gain of the Lambert difference around it (Imhof: flat
        /// ground a light neutral, faces to the sun lighter, faces away darker). Cast shadow keeps ShadowKeep of the tone.</summary>
        public const float ToneFlat = 0.80f, ToneGain = 1.25f, ShadowKeep = 0.22f;

        /// <summary>Rock shows from RockFromDeg (full at RockFullDeg): faces too steep to hold snow (avalanche practice: snow sloughs off
        /// above about 45-50 degrees). The groomed edge darkens the tone by GroomEdgeTone at the swath edge.</summary>
        public const float RockFromDeg = 47f, RockFullDeg = 57f, GroomEdgeTone = 0.14f;

        /// <summary>Soft posterize: the snow ramp breaks into this many washes with soft brush edges (painted, not a CG gradient).</summary>
        public const int Washes = 5;

        /// <summary>Ambient occlusion radii (m) and directions; strength of the gully darkening.</summary>
        public const int AoDirs = 8;
        public const float AoR0 = 14f, AoR1 = 34f, AoR2 = 80f, AoStrength = 1.15f;

        /// <summary>Cast shadow march: first step, growth per step, reach (m), and the penumbra (m at the start + share of the distance).</summary>
        public const float ShadowStepM = 8f, ShadowGrowth = 1.22f, ShadowReachM = 1600f, PenumbraM = 5f, PenumbraShare = 0.05f;

        // ---- palette (display sRGB 0..255; every value from first principles, see the P0 report section 2) ---------------------------

        /// <summary>Snow in full sun: albedo ~0.9 under a ~5000 K mid-day sun (slightly warm white).</summary>
        public static readonly float3 SnowLit = new float3(253f, 249f, 239f);
        /// <summary>Snow at grazing sun: the sun's share low, the sky's share high: a cool light gray-lavender.</summary>
        public static readonly float3 SnowMid = new float3(220f, 225f, 239f);
        /// <summary>Snow in core shadow: lit by the blue sky dome only (~10,000 K): saturated mid blue.</summary>
        public static readonly float3 SnowShadow = new float3(104f, 128f, 190f);
        /// <summary>Snow in shadow that faces lit snow: sky + bounce from the sunlit slope opposite: a lighter, warmer lavender.</summary>
        public static readonly float3 SnowReflect = new float3(166f, 176f, 218f);
        /// <summary>Snow under the canopy: the sky dome mostly blocked by needles, so dim and slightly green-blue (shade of conifers).</summary>
        public static readonly float3 FloorShade = new float3(52f, 70f, 84f), FloorLit = new float3(92f, 110f, 118f);
        /// <summary>Conifer foliage: spruce needles reflect little and mostly green; the lit side warms, the shade side takes sky blue.</summary>
        public static readonly float3 ConiferLitLow = new float3(82f, 120f, 64f), ConiferLitHigh = new float3(106f, 128f, 100f);
        public static readonly float3 ConiferShade = new float3(24f, 46f, 44f);
        /// <summary>The "lit" side of a conifer on a face in shadow: only sky light, so a muted blue-green.</summary>
        public static readonly float3 ConiferShadeLit = new float3(50f, 74f, 82f);
        /// <summary>Snow caught on branches (lit snow, a little grayer: small facets in the foliage's shade).</summary>
        public static readonly float3 BranchSnow = new float3(236f, 239f, 246f);
        /// <summary>Winter broadleaf: bare twigs, gray-brown bark against snow seen through them (a lacy, half-transparent crown).</summary>
        public static readonly float3 BareCrown = new float3(96f, 84f, 90f), BareTrunk = new float3(58f, 48f, 50f);
        /// <summary>Tree shadow on snow: a multiply that leaves only the sky's blue (shadow snow / lit snow per channel).</summary>
        public static readonly float3 TreeShadowMul = new float3(0.60f, 0.68f, 0.86f);
        /// <summary>Rock (granite-gray, lit) and rock in shadow (sky-blue cast, darker): only on faces too steep to hold snow.</summary>
        public static readonly float3 RockLit = new float3(138f, 126f, 120f), RockShade = new float3(72f, 76f, 104f);
        /// <summary>Sky: zenith and horizon of a clear winter sky (Rayleigh: deep blue up high, pale at the horizon).</summary>
        public static readonly float3 SkyZenith = new float3(58f, 104f, 174f), SkyHorizon = new float3(202f, 218f, 238f);
        /// <summary>Aerial perspective: distant ground fades toward the horizon sky.</summary>
        public static readonly float3 Haze = new float3(196f, 211f, 233f);
        /// <summary>Buildings: stained timber walls (lit / shade), a snow roof (lit / shade), the eave line, tungsten window light (~2700 K).</summary>
        public static readonly float3 WallLit = new float3(170f, 116f, 76f), WallShade = new float3(98f, 66f, 54f);
        public static readonly float3 RoofLit = new float3(244f, 244f, 246f), RoofShade = new float3(158f, 172f, 210f);
        public static readonly float3 Eave = new float3(66f, 50f, 46f), WindowLight = new float3(255f, 208f, 122f);
        /// <summary>Lift steel: rope and towers, near black with a little sky blue.</summary>
        public static readonly float3 LiftSteel = new float3(40f, 38f, 46f);

        // ---- forest constants --------------------------------------------------------------------------------------------------------

        /// <summary>Tree strokes are drawn larger than true scale (painters do: a true 15 m spruce is 4-8 px on a 1024 px map). The size
        /// floor keeps a far or small tree a readable stroke; strokes shrink a little with depth (the painter's own distance cue).</summary>
        public const float TreeScale = 1.5f, TreeMinPx = 4.5f, TreeMaxPx = 22f, TreeDepthShrink = 0.25f;

        /// <summary>A swath is cleared a little wider than true (half width x TrailClearScale + TrailClearPadM) so it survives the enlarged
        /// tree strokes at its edges (painters widen runs too).</summary>
        public const float TrailClearScale = 1.25f, TrailClearPadM = 5f;

        /// <summary>Conifer stroke: base half width as a share of the height, tiers of branches (the zigzag of one wet brush stroke).</summary>
        public const float ConiferWidth = 0.36f;

        /// <summary>Height share (0 valley .. 1 summit) from which tree tips carry snow, full at the second value; strokes shrink above
        /// TreeShrinkShare (wind-stunted trees near the tree line).</summary>
        public const float SnowTipFrom = 0.38f, SnowTipFull = 0.75f, TreeShrinkShare = 0.55f;

        /// <summary>Forest floor tint strength under a closed canopy (TrailMapRules.ForestShares cover = 1).</summary>
        public const float FloorAlpha = 0.70f;

        /// <summary>Trees kept inside a trail swath, by trail kind (the map shows trails as cut; glades keep their thinned stand).</summary>
        public const float KeepGroomed = 0f, KeepNatural = 0.05f, KeepGlade = 0.38f, KeepBowl = 0f;

        // ---- trail kinds (TrailRules.Trail*, plus Glade for the panorama's input; the map's TRAIL_KIND has no glade yet) ------------------

        public const byte KindNone = 0, KindGroomed = 1, KindNatural = 2, KindCatTrack = 3, KindBowl = 4, KindGlade = 5;

        // ---- view ---------------------------------------------------------------------------------------------------------------------

        /// <summary>One view of the scene. Depth d = (p - Center) . Fwd (m, grows away from the viewer), lateral l = (p - Center) . Right.
        /// Screen: column = ColCenter + l Scale, row = RowBase - up Scale (row 0 at the top).</summary>
        public struct View
        {
            public float AzDeg;
            public float2 Fwd, Right, Center;
            /// <summary>The resort's depth range (front, back).</summary>
            public float DA, DB;
            /// <summary>The depth table: DMin .. DMin + (TableCount - 1) TableStepM.</summary>
            public float DMin;
            public int TableCount;
            public float Phi0, Phi1, Phi2, K, KFar, HRef;
            public float Scale, ColCenter, RowBase;
            public int Width, Height;
        }

        /// <summary>A view frame for azimuth <paramref name="azDeg"/> (0 = looking north, +z; 90 = looking east, +x). Tables and the
        /// screen fit come later (BuildTables, Fit).</summary>
        public static View MakeView(float azDeg, float2 center, float hRef, float phi0Deg, float phi1Deg, float phi2Deg)
        {
            float a = math.radians(azDeg);
            var v = new View
            {
                AzDeg = azDeg,
                Fwd = new float2(math.sin(a), math.cos(a)),
                Right = new float2(math.cos(a), -math.sin(a)),
                Center = center,
                Phi0 = math.radians(phi0Deg),
                Phi1 = math.radians(phi1Deg),
                Phi2 = math.radians(phi2Deg),
                K = Exaggeration,
                KFar = Exaggeration,
                HRef = hRef,
                Scale = 1f,
            };
            return v;
        }

        public static float DepthOf(in View v, float x, float z) => (x - v.Center.x) * v.Fwd.x + (z - v.Center.y) * v.Fwd.y;

        public static float LateralOf(in View v, float x, float z) => (x - v.Center.x) * v.Right.x + (z - v.Center.y) * v.Right.y;

        public static float2 WorldOf(in View v, float l, float d) => v.Center + v.Right * l + v.Fwd * d;

        /// <summary>The progressive pitch (radians): Phi0 up to the resort's front, easing to Phi1 at its back, then to Phi2 over BackRampM.</summary>
        public static float PhiAt(in View v, float d)
        {
            float t1 = math.smoothstep(v.DA, math.max(v.DB, v.DA + 1f), d);
            float t2 = math.smoothstep(v.DB, v.DB + BackRampM, d);
            float phi = v.Phi0 + (v.Phi1 - v.Phi0) * t1 + (v.Phi2 - v.Phi1) * t2;
            float past = d - (v.DB + BackRampM);
            return past > 0f ? phi * math.exp(-past / FarDecayM) : phi;
        }

        /// <summary>The vertical exaggeration: K over the resort and KeepM behind it, easing to KFar (the backdrop bend) beyond.</summary>
        public static float KAt(in View v, float d) => v.K + (v.KFar - v.K) * math.smoothstep(v.DB + KeepM, v.DB + KeepM + BackRampM * 0.6f, d);

        /// <summary>Fills the tables: f = F(d) (ground screen-up at HRef), c = K(d) cos(phi(d)) (screen-up per m of height). Midpoint rule.</summary>
        public static void BuildTables<T>(in View v, ref T fTab, ref T cTab) where T : struct, TrailMapRules.IFloatGrid
        {
            float f = 0f;
            for (int i = 0; i < v.TableCount; i++)
            {
                float d = v.DMin + i * TableStepM;
                if (i > 0)
                    f += math.sin(PhiAt(v, d - TableStepM * 0.5f)) * TableStepM;
                fTab.Set(i, f);
                cTab.Set(i, KAt(v, d) * math.cos(PhiAt(v, d)));
            }
        }

        /// <summary>A table value at depth <paramref name="d"/>: linear between entries; before DMin the front slope continues (sin Phi0).</summary>
        public static float Tab<T>(ref T tab, in View v, float d, bool isF) where T : struct, TrailMapRules.IFloatGrid
        {
            float g = (d - v.DMin) / TableStepM;
            if (g <= 0f)
                return isF ? tab.Get(0) + g * TableStepM * math.sin(v.Phi0) : tab.Get(0);
            int n = v.TableCount;
            if (g >= n - 1)
                return tab.Get(n - 1);
            int i = (int)g;
            float t = g - i;
            return tab.Get(i) + (tab.Get(i + 1) - tab.Get(i)) * t;
        }

        /// <summary>Screen-up (m, before Scale) of a point at depth <paramref name="d"/> and height <paramref name="h"/>.</summary>
        public static float UpOf<T>(ref T fTab, ref T cTab, in View v, float d, float h) where T : struct, TrailMapRules.IFloatGrid =>
            Tab(ref fTab, v, d, true) + Tab(ref cTab, v, d, false) * (h - v.HRef);

        /// <summary>A world point to the screen: (column, row, depth). Pixel centers sit at integer + 0.5.</summary>
        public static float3 Project<T>(ref T fTab, ref T cTab, in View v, float x, float z, float h) where T : struct, TrailMapRules.IFloatGrid
        {
            float d = DepthOf(v, x, z);
            return new float3(v.ColCenter + LateralOf(v, x, z) * v.Scale, v.RowBase - UpOf(ref fTab, ref cTab, v, d, h) * v.Scale, d);
        }

        /// <summary>The screen fit: the content box (lateral lMin..lMax, screen-up uMin..uMax, m) into a <paramref name="w"/> x
        /// <paramref name="h"/> frame, its bottom at <paramref name="bottomShare"/> of the height, its top no higher than
        /// <paramref name="topShare"/>, side margins <paramref name="sideShare"/>. Centered on the content laterally. Returns the scale.</summary>
        public static float Fit(ref View v, float lMin, float lMax, float uMin, float uMax, int w, int h, float topShare, float bottomShare, float sideShare)
        {
            float sx = w * (1f - 2f * sideShare) / math.max(lMax - lMin, 1f);
            float sy = h * (bottomShare - topShare) / math.max(uMax - uMin, 1f);
            float s = math.min(sx, sy);
            v.Scale = s;
            v.Width = w;
            v.Height = h;
            v.ColCenter = w * 0.5f - (lMin + lMax) * 0.5f * s;
            // height-limited: the content spans topShare..bottomShare; width-limited: it sits centered in that band, a little low
            float spare = h * (bottomShare - topShare) - (uMax - uMin) * s;
            v.RowBase = h * bottomShare - spare * 0.35f + uMin * s;
            return s;
        }

        // ---- march --------------------------------------------------------------------------------------------------------------------

        /// <summary>One screen column, front to back with a y-buffer. Writes depth (signed m; Sky = no terrain) and the world point (x, z, height) of
        /// every pixel of column <paramref name="col"/> (index row x Width + col). Between two samples the rows they uncover take the
        /// interpolated point (steep faces stay smooth). Returns the number of height samples taken.</summary>
        public static int MarchColumn<TH, TT, TO>(ref TH hf, ref TT fTab, ref TT cTab, in View v, int col, float dMax,
            ref TO depth, ref TO wx, ref TO wz, ref TO wh)
            where TH : struct, IHeightField where TT : struct, TrailMapRules.IFloatGrid where TO : struct, TrailMapRules.IFloatGrid
        {
            int w = v.Width, hgt = v.Height;
            float l = (col + 0.5f - v.ColCenter) / v.Scale;
            int ybuf = hgt;   // rows >= ybuf are filled
            float d = v.DMin;
            float2 p = WorldOf(v, l, d);
            float hp = hf.Height(p.x, p.y);
            float prevRow = v.RowBase - UpOf(ref fTab, ref cTab, v, d, hp) * v.Scale;
            float px = p.x, pz = p.y, ph = hp, pd = d;
            int samples = 1;
            while (d < dMax && ybuf > 0)
            {
                float step = MarchPx / (v.Scale * math.max(math.sin(PhiAt(v, d)), 0.02f));
                d += math.clamp(step, MarchMinM, MarchMaxM);
                p = WorldOf(v, l, d);
                float h = hf.Height(p.x, p.y);
                samples++;
                float row = v.RowBase - UpOf(ref fTab, ref cTab, v, d, h) * v.Scale;
                int top = (int)math.ceil(row - 0.5f);   // the first row whose center the surface covers
                if (top < ybuf)
                {
                    int from = math.max(top, 0);
                    for (int r = ybuf - 1; r >= from; r--)
                    {
                        float center = r + 0.5f;
                        float t = prevRow > row ? math.saturate((prevRow - center) / (prevRow - row)) : 1f;
                        int i = r * w + col;
                        depth.Set(i, math.lerp(pd, d, t));
                        wx.Set(i, math.lerp(px, p.x, t));
                        wz.Set(i, math.lerp(pz, p.y, t));
                        wh.Set(i, math.lerp(ph, h, t));
                    }
                    ybuf = from;
                }
                prevRow = row;
                px = p.x;
                pz = p.y;
                ph = h;
                pd = d;
            }
            for (int r = ybuf - 1; r >= 0; r--)
                depth.Set(r * w + col, Sky);
            return samples;
        }

        /// <summary>True when a point at depth <paramref name="d"/> projected to pixel index <paramref name="i"/> is not hidden by nearer
        /// terrain: the terrain shown there is at the point's depth or behind it (within <paramref name="tolM"/>), or it is sky.</summary>
        public static bool Visible(float shownDepth, float d, float tolM) => IsSky(shownDepth) || shownDepth >= d - tolM;

        /// <summary>The depth of a sky pixel. Depth is signed (m from the view center along the view), so sky needs its own mark.</summary>
        public const float Sky = 3.0e38f;

        public static bool IsSky(float depth) => depth > 1.0e38f;

        // ---- light map -----------------------------------------------------------------------------------------------------------------

        /// <summary>The direction to the sun (x, y up, z) for a view azimuth: SunRelDeg off the view axis, SunAltDeg up.</summary>
        public static float3 SunDir(float viewAzDeg)
        {
            float a = math.radians(viewAzDeg + SunRelDeg), e = math.radians(SunAltDeg);
            return new float3(math.sin(a) * math.cos(e), math.sin(e), math.cos(a) * math.cos(e));
        }

        /// <summary>The ground normal from heights at +- <paramref name="span"/> m (a wide span: a pre-blur that hides terraced road cuts).</summary>
        public static float3 NormalAt<TH>(ref TH hf, float x, float z, float span) where TH : struct, IHeightField
        {
            float e = hf.Height(x + span, z), wv = hf.Height(x - span, z), n = hf.Height(x, z + span), s = hf.Height(x, z - span);
            float ne = hf.Height(x + span, z + span), nw = hf.Height(x - span, z + span), se = hf.Height(x + span, z - span), sw = hf.Height(x - span, z - span);
            float dx = ((e - wv) * 2f + (ne - nw) + (se - sw)) / (8f * span);
            float dz = ((n - s) * 2f + (ne - se) + (nw - sw)) / (8f * span);
            return math.normalize(new float3(-dx, 1f, -dz));
        }

        /// <summary>One light-map cell: x = direct light (Lambert as a tone around ToneFlat, times the soft cast shadow, 0..1), y = ambient
        /// openness (1 open .. 0 deep gully), z = slope (degrees), w = reflected light (0..1: a face turned away from the sun that sees lit
        /// snow and open sky).</summary>
        public static float4 LightCell<TH>(ref TH hf, float x, float z, float span, float3 sun) where TH : struct, IHeightField
        {
            float h = hf.Height(x, z);
            float3 n = NormalAt(ref hf, x, z, span);
            float lam = math.max(0f, math.dot(n, sun));
            float tone = math.saturate(ToneFlat + ToneGain * (lam - sun.y));
            // ambient occlusion: horizon elevation in AoDirs directions at three radii
            float occ = 0f;
            for (int a = 0; a < AoDirs; a++)
            {
                float ang = a * (2f * math.PI / AoDirs) + 0.3f;
                float ca = math.cos(ang), sa = math.sin(ang);
                float m = math.max((hf.Height(x + ca * AoR0, z + sa * AoR0) - h) / AoR0,
                          math.max((hf.Height(x + ca * AoR1, z + sa * AoR1) - h) / AoR1, (hf.Height(x + ca * AoR2, z + sa * AoR2) - h) / AoR2));
                occ += math.atan(math.max(m, 0f)) / (math.PI * 0.5f);
            }
            float open = math.saturate(1f - AoStrength * occ / AoDirs);
            // soft cast shadow toward the sun
            float lit = 1f;
            float2 toSun = math.normalizesafe(new float2(sun.x, sun.z));
            float rise = sun.y / math.max(math.length(new float2(sun.x, sun.z)), 1e-3f);
            for (float t = ShadowStepM; t < ShadowReachM; t *= ShadowGrowth)
            {
                float over = hf.Height(x + toSun.x * t, z + toSun.y * t) - (h + t * rise);
                if (over > 0f)
                {
                    lit = math.min(lit, 1f - math.saturate(over / (PenumbraM + t * PenumbraShare)));
                    if (lit <= 0f)
                        break;
                }
            }
            float direct = tone * math.lerp(ShadowKeep, 1f, lit);
            // reflected light: a face turned from the sun, open to the sky and to lit snow across from it
            float away = math.saturate(-math.dot(math.normalizesafe(new float2(n.x, n.z)), toSun)) * math.saturate(1f - n.y + 0.15f);
            float bounce = math.saturate(0.35f + 0.65f * away) * open;
            float slope = math.degrees(math.acos(math.saturate(n.y)));
            return new float4(direct, open, slope, bounce);
        }

        // ---- shade ---------------------------------------------------------------------------------------------------------------------

        /// <summary>What the shade pass knows about one ground pixel.</summary>
        public struct Surface
        {
            /// <summary>LightCell's four values.</summary>
            public float Direct, Open, SlopeDeg, Bounce;
            /// <summary>Height share 0 valley .. 1 summit of the resort's range.</summary>
            public float HeightShare;
            /// <summary>Forest cover 0..1 (TrailMapRules.ForestShares).</summary>
            public float Cover;
            /// <summary>Trail coverage 0..1 by kind (soft edges): groomed (with cat tracks), natural (with glades), bowl.</summary>
            public float Groomed, Natural, Bowl;
            /// <summary>Aerial perspective 0 clear .. 1 horizon haze; Far 0..1 = how much of a backdrop this is (contrast drop).</summary>
            public float Fog, Far;
            /// <summary>World-space brush noise 0..1 (low frequency), fine noise 0..1 (moguls, rock streaks).</summary>
            public float Brush, Fine;
            /// <summary>Medium noise 0..1 stretched across the fall line: where crags break through (rock bands, snow ledges between).</summary>
            public float Crag;
        }

        /// <summary>Soft posterize: <paramref name="t"/> 0..1 into Washes flat washes joined by soft brush edges.</summary>
        public static float Wash(float t)
        {
            float f = math.saturate(t) * Washes;
            float i = math.min(math.floor(f), Washes - 1);
            return (i + math.smoothstep(0.3f, 0.7f, f - i)) / Washes;
        }

        /// <summary>The snow color for a tone (0 core shadow .. 1 full sun) and its reflected light: shadow (blue, lifted toward lavender by
        /// the bounce) -> grazing light (cool) -> full sun (warm).</summary>
        public static float3 SnowColor(float tone, float bounce)
        {
            float3 shadow = math.lerp(SnowShadow, SnowReflect, math.saturate(bounce));
            return tone < 0.5f ? math.lerp(shadow, SnowMid, tone * 2f) : math.lerp(SnowMid, SnowLit, (tone - 0.5f) * 2f);
        }

        /// <summary>The painted ground color of one pixel.</summary>
        public static float3 GroundColor(in Surface s)
        {
            // groomed snow: smoother (less brush and AO texture) and a little brighter; natural: mogul stipple; bowls: wind-pressed washes
            float groom = math.saturate(s.Groomed);
            float brush = (s.Brush - 0.5f) * 0.10f * (1f - 0.8f * groom);
            float open = math.lerp(s.Open, 1f, 0.6f * groom);
            float tone = s.Direct * (0.62f + 0.38f * open) + brush + 0.06f * groom * s.Direct;
            float mogul = s.Natural * math.smoothstep(0.62f, 0.9f, s.Fine) * 0.10f;
            tone -= mogul;
            // the groomed edge: a faint cool line where the smooth snow meets the untouched snow (it reads in open terrain too)
            float edge = 1f - math.abs(2f * groom - 1f);
            tone -= GroomEdgeTone * edge;
            float3 c = SnowColor(Wash(tone), s.Bounce * (0.6f + 0.4f * open));
            // gullies: AO pulls toward the cool shadow (not toward black)
            c = math.lerp(math.lerp(SnowShadow, c, 0.5f), c, open);
            // rock on faces too steep to hold snow (ledges keep snow: fine noise)
            float rock = math.smoothstep(RockFromDeg, RockFullDeg, s.SlopeDeg + 8f * (s.Fine - 0.5f)) * (1f - groom) * math.smoothstep(0.50f, 0.56f, s.Crag);
            if (rock > 0f)
            {
                // crags: lit rock only on the sun side, with snow caught on ledges (the fine noise)
                float streak = math.saturate(math.smoothstep(0.45f, 0.85f, s.Direct) * (0.6f + 0.6f * s.Fine));
                float ledge = math.smoothstep(0.7f, 0.85f, s.Fine);
                c = math.lerp(c, math.lerp(RockShade, RockLit, streak), rock * 0.9f * (1f - ledge));
            }
            // the forest floor: the canopy's shade over the snow (trees are strokes on top; this makes a stand read as a mass)
            float floor = math.saturate(s.Cover) * FloorAlpha * (1f - groom) * (1f - 0.7f * s.Far);
            c = math.lerp(c, math.lerp(FloorShade, FloorLit, math.saturate(s.Direct)), floor);
            // backdrop: lower contrast toward the mid tone, then aerial perspective
            c = math.lerp(c, math.lerp(c, new float3(214f, 222f, 238f), 0.45f), s.Far);
            return math.lerp(c, Haze, math.saturate(s.Fog));
        }

        /// <summary>The sky at <paramref name="row01"/> (0 top .. 1 the horizon row) with a cloud amount 0..1.</summary>
        public static float3 SkyColor(float row01, float cloud)
        {
            float3 c = math.lerp(SkyZenith, SkyHorizon, math.pow(math.saturate(row01), 1.6f));
            return math.lerp(c, new float3(248f, 249f, 252f), math.saturate(cloud) * 0.55f);
        }

        // ---- strokes ------------------------------------------------------------------------------------------------------------------

        /// <summary>A tree's stroke height in pixels at depth share <paramref name="depth01"/> (0 resort front .. 1 its back), from its
        /// true height and the table's screen-up per m (<paramref name="upPerM"/> = K cos phi) and the scale.</summary>
        public static float TreePx(float heightM, float upPerM, float scale, float depth01, float heightShare)
        {
            float shrink = 1f - TreeDepthShrink * math.saturate(depth01);
            float stunt = 1f - 0.35f * math.smoothstep(TreeShrinkShare, 1f, heightShare);
            return math.clamp(heightM * TreeScale * upPerM * scale * shrink * stunt, TreeMinPx, TreeMaxPx);
        }

        /// <summary>Blends <paramref name="c"/> over pixel (<paramref name="x"/>, <paramref name="y"/>) at <paramref name="a"/>.</summary>
        public static void Blend<TC>(ref TC img, int w, int h, int x, int y, float3 c, float a) where TC : struct, IColorBuffer
        {
            if (x < 0 || y < 0 || x >= w || y >= h || a <= 0f)
                return;
            int i = y * w + x;
            img.Set(i, math.lerp(img.Get(i), c, math.saturate(a)));
        }

        /// <summary>Multiplies pixel (x, y) by <paramref name="m"/> at strength <paramref name="a"/> (a shadow wash).</summary>
        public static void Multiply<TC>(ref TC img, int w, int h, int x, int y, float3 m, float a) where TC : struct, IColorBuffer
        {
            if (x < 0 || y < 0 || x >= w || y >= h || a <= 0f)
                return;
            int i = y * w + x;
            float3 c = img.Get(i);
            img.Set(i, math.lerp(c, c * m, math.saturate(a)));
        }

        /// <summary>A tree's shadow on the snow: a tapered soft stroke from its base (bx, by) to the projected tip (tx, ty), width
        /// <paramref name="widthPx"/> at the base.</summary>
        public static void PaintTreeShadow<TC>(ref TC img, int w, int h, float bx, float by, float tx, float ty, float widthPx, float strength)
            where TC : struct, IColorBuffer
        {
            float2 a = new float2(bx, by), b = new float2(tx, ty);
            float2 ab = b - a;
            float len2 = math.max(math.lengthsq(ab), 1e-4f);
            int x0 = (int)math.floor(math.min(bx, tx) - widthPx - 1f), x1 = (int)math.ceil(math.max(bx, tx) + widthPx + 1f);
            int y0 = (int)math.floor(math.min(by, ty) - widthPx - 1f), y1 = (int)math.ceil(math.max(by, ty) + widthPx + 1f);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float2 p = new float2(x + 0.5f, y + 0.5f);
                    float t = math.saturate(math.dot(p - a, ab) / len2);
                    float half = widthPx * 0.5f * (1f - 0.75f * t);
                    float dist = math.length(p - (a + ab * t));
                    float cov = math.saturate(half - dist + 0.5f);
                    Multiply(ref img, w, h, x, y, TreeShadowMul, cov * strength * (1f - 0.5f * t));
                }
        }

        /// <summary>The ragged half width of a conifer stroke at <paramref name="y01"/> (0 apex .. 1 base): a triangle with tiers of
        /// branches (the zigzag of one brush stroke) and a per-row wobble from the tree's seed.</summary>
        public static float ConiferHalfWidth(float y01, float hp, uint seed)
        {
            float tiers = math.clamp(math.round(hp / 5f), 2f, 6f);
            float saw = math.frac(y01 * tiers + Hash01(seed * 7u + 3u) * 0.3f);
            float body = y01 * ConiferWidth * hp * (0.78f + 0.36f * saw);
            float wob = (Hash01(seed * 31u + (uint)(y01 * 97f)) - 0.5f) * 0.9f;
            return math.max(0f, body + wob);
        }

        /// <summary>One conifer stroke, base center at (<paramref name="bx"/>, <paramref name="by"/>), <paramref name="hp"/> px tall.
        /// <paramref name="sunSide"/> = -1 sun from the left, +1 from the right. Snow on the lit tiers from SnowTipFrom height share up.</summary>
        public static void PaintConifer<TC>(ref TC img, int w, int h, float bx, float by, float hp, float sunSide, float heightShare, float slopeLight,
            float fade, float3 fadeTo, uint seed) where TC : struct, IColorBuffer
        {
            float vary = (Hash01(seed * 11u) - 0.5f) * 18f;
            float sl = math.saturate(slopeLight);
            float3 lit = math.lerp(ConiferLitLow, ConiferLitHigh, math.saturate(heightShare)) + new float3(vary, vary * 0.8f, vary * 0.4f);
            lit = math.lerp(ConiferShadeLit, lit * (0.92f + 0.22f * sl), math.smoothstep(0.15f, 0.75f, sl));
            float3 shade = ConiferShade * (0.85f + 0.25f * sl) + new float3(vary * 0.25f, vary * 0.4f, vary * 0.3f);
            float snowP = math.smoothstep(SnowTipFrom, SnowTipFull, heightShare) * (0.35f + 0.65f * Hash01(seed * 13u));
            float lean = (Hash01(seed * 5u) - 0.5f) * 0.12f * hp;
            int yTop = (int)math.floor(by - hp), yBot = (int)math.ceil(by);
            for (int y = yTop; y <= yBot; y++)
            {
                float y01 = (y + 0.5f - (by - hp)) / hp;
                if (y01 < 0f || y01 > 1.04f)
                    continue;
                float half = ConiferHalfWidth(math.min(y01, 1f), hp, seed) + 0.35f;
                float cx = bx + lean * (1f - y01);
                float vcov = math.saturate((1.04f - y01) * hp) * math.saturate(y01 * hp + 0.6f);
                int xa = (int)math.floor(cx - half - 1f), xb = (int)math.ceil(cx + half + 1f);
                for (int x = xa; x <= xb; x++)
                {
                    float dx = x + 0.5f - cx;
                    float cov = math.saturate(half - math.abs(dx) + 0.5f) * vcov;
                    if (cov <= 0f)
                        continue;
                    // lit side toward the sun: the split leans into the shade side (about 45 % lit)
                    float side = dx * -sunSide / math.max(half, 0.5f);   // +1 at the sun's edge
                    float litMix = math.smoothstep(-0.25f, 0.15f, side);
                    float3 c = math.lerp(shade, lit, litMix * (0.55f + 0.45f * (1f - y01)));
                    // snow on the branch tiers (lit side, upper two thirds)
                    if (snowP > 0f && y01 < 0.8f && side > -0.3f && Hash01(seed * 31u + (uint)(y * 7 + x * 13)) < snowP * 0.55f)
                        c = BranchSnow;
                    c = math.lerp(c, fadeTo, fade);
                    Blend(ref img, w, h, x, y, c, cov * 0.97f);
                }
            }
        }

        /// <summary>One bare winter broadleaf: a lacy half-transparent crown over a dark trunk.</summary>
        public static void PaintBroadleaf<TC>(ref TC img, int w, int h, float bx, float by, float hp, float fade, float3 fadeTo, uint seed)
            where TC : struct, IColorBuffer
        {
            float rx = hp * 0.24f, ry = hp * 0.40f;
            float cy = by - hp * 0.55f;
            float3 crown = math.lerp(BareCrown + (Hash01(seed * 3u) - 0.5f) * 14f, fadeTo, fade);
            for (int y = (int)math.floor(cy - ry - 1f); y <= (int)math.ceil(by); y++)
                for (int x = (int)math.floor(bx - rx - 1f); x <= (int)math.ceil(bx + rx + 1f); x++)
                {
                    float dx = (x + 0.5f - bx) / rx, dy = (y + 0.5f - cy) / ry;
                    float r = math.sqrt(dx * dx + dy * dy);
                    float lace = Hash01(seed * 17u + (uint)(x * 7 + y * 3)) < 0.55f ? 0.62f : 0.12f;
                    float cov = math.saturate((1f - r) * rx + 0.5f) * lace;
                    Blend(ref img, w, h, x, y, crown, cov);
                }
            float3 trunk = math.lerp(BareTrunk, fadeTo, fade);
            for (int y = (int)math.floor(cy); y <= (int)math.ceil(by); y++)
                Blend(ref img, w, h, (int)math.floor(bx), y, trunk, 0.85f);
        }

        /// <summary>An anti-aliased line of <paramref name="widthPx"/> from a to b.</summary>
        public static void PaintLine<TC>(ref TC img, int w, int h, float2 a, float2 b, float3 c, float widthPx, float alpha)
            where TC : struct, IColorBuffer
        {
            float2 ab = b - a;
            float len2 = math.max(math.lengthsq(ab), 1e-4f);
            int x0 = (int)math.floor(math.min(a.x, b.x) - widthPx - 1f), x1 = (int)math.ceil(math.max(a.x, b.x) + widthPx + 1f);
            int y0 = (int)math.floor(math.min(a.y, b.y) - widthPx - 1f), y1 = (int)math.ceil(math.max(a.y, b.y) + widthPx + 1f);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float2 p = new float2(x + 0.5f, y + 0.5f);
                    float t = math.saturate(math.dot(p - a, ab) / len2);
                    float cov = math.saturate(widthPx * 0.5f - math.length(p - (a + ab * t)) + 0.5f);
                    Blend(ref img, w, h, x, y, c, cov * alpha);
                }
        }

        /// <summary>Fills a convex quad (screen points in order) with 4x supersampled coverage.</summary>
        public static void FillQuad<TC>(ref TC img, int w, int h, float2 a, float2 b, float2 c, float2 d, float3 col, float alpha)
            where TC : struct, IColorBuffer
        {
            float2 lo = math.min(math.min(a, b), math.min(c, d)), hi = math.max(math.max(a, b), math.max(c, d));
            for (int y = (int)math.floor(lo.y); y <= (int)math.ceil(hi.y); y++)
                for (int x = (int)math.floor(lo.x); x <= (int)math.ceil(hi.x); x++)
                {
                    int hits = 0;
                    for (int s = 0; s < 4; s++)
                    {
                        float2 p = new float2(x + 0.25f + 0.5f * (s & 1), y + 0.25f + 0.5f * (s >> 1));
                        if (InConvex(p, a, b, c, d))
                            hits++;
                    }
                    if (hits > 0)
                        Blend(ref img, w, h, x, y, col, alpha * hits * 0.25f);
                }
        }

        private static float2 ProjXY<TT>(ref TT fTab, ref TT cTab, in View v, float2 p, float hgt) where TT : struct, TrailMapRules.IFloatGrid =>
            Project(ref fTab, ref cTab, v, p.x, p.y, hgt).xy;

        private static float Cross(float2 o, float2 a, float2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        /// <summary>Point in a convex quad of either winding.</summary>
        public static bool InConvex(float2 p, float2 a, float2 b, float2 c, float2 d)
        {
            float c0 = Cross(a, b, p), c1 = Cross(b, c, p), c2 = Cross(c, d, p), c3 = Cross(d, a, p);
            return (c0 >= 0f && c1 >= 0f && c2 >= 0f && c3 >= 0f) || (c0 <= 0f && c1 <= 0f && c2 <= 0f && c3 <= 0f);
        }

        /// <summary>A small painted building: footprint center (x, z), ground height <paramref name="g"/>, size w x d (m, already
        /// exaggerated), wall height <paramref name="wallM"/>, a gable roof along the long side, rotated <paramref name="angDeg"/>.
        /// Walls that face the viewer, the two roof planes, warm windows on the lit walls. Painter's order: back faces first.</summary>
        public static void PaintBuilding<TC, TT>(ref TC img, ref TT fTab, ref TT cTab, in View v, float x, float z, float g, float wM, float dM,
            float wallM, float angDeg, float3 sun, float fog, uint seed) where TC : struct, IColorBuffer where TT : struct, TrailMapRules.IFloatGrid
        {
            float a = math.radians(angDeg);
            float2 ax = new float2(math.cos(a), -math.sin(a)) * (wM * 0.5f), az = new float2(math.sin(a), math.cos(a)) * (dM * 0.5f);
            float2 c0 = new float2(x, z) - ax - az, c1 = new float2(x, z) + ax - az, c2 = new float2(x, z) + ax + az, c3 = new float2(x, z) - ax + az;
            float roofM = wallM + math.min(wM, dM) * 0.42f;
            float2 r0 = new float2(x, z) - ax, r1 = new float2(x, z) + ax;   // ridge along the w axis
            float2 g0 = ProjXY(ref fTab, ref cTab, v, c0, g), g1 = ProjXY(ref fTab, ref cTab, v, c1, g), g2 = ProjXY(ref fTab, ref cTab, v, c2, g), g3 = ProjXY(ref fTab, ref cTab, v, c3, g);
            float2 t0 = ProjXY(ref fTab, ref cTab, v, c0, g + wallM), t1 = ProjXY(ref fTab, ref cTab, v, c1, g + wallM), t2 = ProjXY(ref fTab, ref cTab, v, c2, g + wallM), t3 = ProjXY(ref fTab, ref cTab, v, c3, g + wallM);
            float2 q0 = ProjXY(ref fTab, ref cTab, v, r0, g + roofM), q1 = ProjXY(ref fTab, ref cTab, v, r1, g + roofM);
            float2 toViewer = -v.Fwd;
            float2 sunXZ = math.normalizesafe(new float2(sun.x, sun.z));
            float3 haze = Haze;
            // four walls: outward normals -az (c0c1), +ax (c1c2), +az (c2c3), -ax (c3c0); draw the ones facing the viewer
            for (int k = 0; k < 4; k++)
            {
                float2 nrm = k == 0 ? -az : k == 1 ? ax : k == 2 ? az : -ax;
                float2 nn = math.normalizesafe(nrm);
                if (math.dot(nn, toViewer) <= 0f)
                    continue;
                float litK = math.saturate(math.dot(nn, sunXZ) * 0.9f + 0.35f);
                float3 col = math.lerp(math.lerp(WallShade, WallLit, litK), haze, fog);
                float2 ga = k == 0 ? g0 : k == 1 ? g1 : k == 2 ? g2 : g3, gb = k == 0 ? g1 : k == 1 ? g2 : k == 2 ? g3 : g0;
                float2 ta = k == 0 ? t0 : k == 1 ? t1 : k == 2 ? t2 : t3, tb = k == 0 ? t1 : k == 1 ? t2 : k == 2 ? t3 : t0;
                FillQuad(ref img, v.Width, v.Height, ga, gb, tb, ta, col, 1f);
                // gable ends (the walls across the ridge, k = 1 and 3) get the roof triangle as wall
                if (k == 1 || k == 3)
                {
                    float2 apex = k == 1 ? q1 : q0;
                    FillQuad(ref img, v.Width, v.Height, ta, tb, apex, apex, col, 1f);
                }
                // windows: a row of warm lights along the wall's lower half (2 px dots), skipped on short walls
                float len = math.length(gb - ga);
                int nWin = (int)math.floor(len / 5f);
                for (int i = 1; i <= nWin; i++)
                {
                    float t = i / (nWin + 1f);
                    float2 wp = math.lerp(math.lerp(ga, gb, t), math.lerp(ta, tb, t), 0.45f);
                    float on = Hash01(seed * 19u + (uint)(k * 7 + i)) < 0.8f ? 1f : 0f;
                    Blend(ref img, v.Width, v.Height, (int)math.floor(wp.x), (int)math.floor(wp.y), math.lerp(WindowLight, haze, fog), on * 0.95f);
                    Blend(ref img, v.Width, v.Height, (int)math.floor(wp.x), (int)math.floor(wp.y) - 1, math.lerp(WindowLight, haze, fog), on * 0.6f);
                }
            }
            // roof planes: the -az side (c0c1 eave) and the +az side (c3c2 eave), the far one first
            float2 nA = math.normalizesafe(-az), nB = math.normalizesafe(az);
            bool aFirst = math.dot(nA, toViewer) < math.dot(nB, toViewer);
            for (int pass = 0; pass < 2; pass++)
            {
                bool sideA = (pass == 0) == aFirst;
                float2 nn = sideA ? nA : nB;
                float litK = math.saturate(0.55f + 0.6f * math.dot(nn, sunXZ));
                float3 col = math.lerp(math.lerp(RoofShade, RoofLit, litK), haze, fog);
                if (sideA)
                    FillQuad(ref img, v.Width, v.Height, t0, t1, q1, q0, col, 1f);
                else
                    FillQuad(ref img, v.Width, v.Height, t3, t2, q1, q0, col, 1f);
            }
            // the eave line on the viewer's side: a thin dark edge that separates the snow roof from the snow behind
            float2 e0 = math.dot(nA, toViewer) > 0f ? t0 : t3, e1 = math.dot(nA, toViewer) > 0f ? t1 : t2;
            PaintLine(ref img, v.Width, v.Height, e0, e1, math.lerp(Eave, haze, fog), 1f, 0.9f);
        }

        // ---- view choice --------------------------------------------------------------------------------------------------------------

        /// <summary>The azimuth score: the visible trail length (every trail weighted by sqrt of its length, so a long one cannot win alone;
        /// passed in as <paramref name="weightedVisible"/>) times a bonus for looking uphill (the base at the bottom, as resort maps do)
        /// minus a penalty per hidden lift end.</summary>
        public static float AzimuthScore(float weightedVisible, float uphillCos, int hiddenLiftEnds) =>
            weightedVisible * (0.8f + 0.2f * uphillCos) * math.pow(0.85f, hiddenLiftEnds);

        // ---- noise --------------------------------------------------------------------------------------------------------------------

        /// <summary>A stable hash to 0..1 (no shimmer between builds).</summary>
        public static float Hash01(uint n)
        {
            n ^= n >> 16;
            n *= 0x7feb352du;
            n ^= n >> 15;
            n *= 0x846ca68bu;
            n ^= n >> 16;
            return (n & 0xFFFFFF) / (float)0x1000000;
        }

        /// <summary>Smooth value noise 0..1 on a unit lattice.</summary>
        public static float Noise(float x, float y, uint seed)
        {
            float fx0 = math.floor(x), fy0 = math.floor(y);
            int x0 = (int)fx0, y0 = (int)fy0;
            float tx = math.smoothstep(0f, 1f, x - fx0), ty = math.smoothstep(0f, 1f, y - fy0);
            float H(int a, int b) => Hash01((uint)(a * 73856093) ^ (uint)(b * 19349663) ^ seed);
            return math.lerp(math.lerp(H(x0, y0), H(x0 + 1, y0), tx), math.lerp(H(x0, y0 + 1), H(x0 + 1, y0 + 1), tx), ty);
        }
    }
}
