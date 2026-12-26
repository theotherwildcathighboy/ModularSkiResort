// Pure rules of the painted panorama trail map (1.1 spike P0, docs research 1.1 PANORAMA-MAP-RESEARCH section 2.2 approach (a)).
// A software oblique renderer: every pass is a scalar kernel over caller-owned buffers (struct generics, as TrailMapRules.IFloatGrid),
// so the P1 Burst jobs call the same code the test host tests/PanoramaBatch calls on float[] arrays. Not wired to any system yet.
// Passes (one Burst job each in P1):
// 1. View + tables: azimuth frame (forward = view direction, right = screen right), the progressive pitch phi(d) (steep in front, flat
//    at the back of the resort, near flat beyond), screen up = F(d) + K(d) cos(phi(d)) (h - HRef) with F(d) = integral of sin(phi).
//    Parallel along the lateral axis (no vanishing point). Beyond the resort the vertical scale eases to KFar (the backdrop bend).
// 2. Light map in world space (LightCell -> LightSample): normal from a pre-blurred span plus a wide 90 m normal, Lambert from the
//    view-relative sun (SunDir; the side per view), slope-compensated heightmap ambient occlusion, a soft cast shadow, bounce light.
// 3. March (MarchColumn): one screen column front to back with a y-buffer (voxel-space scan): occlusion for free, one world position and
//    depth per pixel (labels, hover and visibility read it).
// 4. Shade (GroundColor, SkyColor, BackdropColor): form tone x AO -> fall-line warp -> washes -> the six-stop snow ramp -> groomed
//    lift and warmth -> cast shadow as a multiply -> micro texture after the wash -> rock (PanoramaRocks) -> stand shadow -> conifer mass
//    (ForestMass) -> broadleaf stand wash (WashTint) -> backdrop planes -> aerial perspective.
// 4b. Screen-space passes: swath edges (SwathEdge: berm shadow in the lee, highlight on the sunward edge), the forest mass lifted to
//    the stands' tops (ForestMass), the foreground wash (Foreground) after the strokes.
// 5. Strokes back to front: building pads and cast shadows (PaintBuildingPad, PaintBuildingShadow), tree shadows (PaintTreeShadow),
//    then trees (PaintConifer in 5 archetypes, PaintSnag for dead trees, PaintFan for bare broadleaf; stand interiors carried by the mass) and
//    buildings (PaintBuilding: roof light from the 3D plane normal); lift lines last (towers capped in pixels, a sagging rope: RopeHeight).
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

        /// <summary>Sun, view-relative: SunOffDeg from the view axis (a little over 90 = from the side and slightly behind the viewer, on
        /// the side View.SunSign picks per view) and SunAltDeg up. A side light keeps one flank of every ridge in shade (the relief) and
        /// throws tree shadows across the fall line; the slight backward share lifts the faces turned to the viewer above flat ground.</summary>
        public const float SunOffDeg = 112f, SunAltDeg = 36f;

        /// <summary>The tone of flat lit snow (0 core shadow .. 1 full sun) and the gain of the Lambert difference around it (Imhof: flat
        /// ground a light neutral, faces to the sun lighter, faces away darker). The value budget: flat open snow sits on the middle of
        /// the 0.6 wash (a toned cool white), so pure warm white stays for groomed snow and faces turned to the sun. Cast shadow keeps
        /// ShadowKeep of the tone (Direct, for strokes and the gates; the snow itself takes the cast shadow as a multiply layer).</summary>
        public const float ToneFlat = 0.60f, ToneGain = 1.25f, ShadowKeep = 0.22f;

        /// <summary>The wide normal (span m) and its gain: slow warm / cool undulation across plains and bowls (multi-scale shading).</summary>
        public const float WideSpanM = 90f, WideGain = 0.9f;

        /// <summary>Wash-edge warp: the tone moves by up to WarpTone with noise stretched down the fall line, so wash edges run down the
        /// slope as brush tongues instead of rings around it. MicroAmp: the brush texture after the wash (a multiply, +-).</summary>
        public const float WarpTone = 0.10f, MicroAmp = 0.05f;

        /// <summary>Groomed snow is GroomLift (one wash) lighter than the snow around it and, in sun, pulled by GroomBright toward a near
        /// neutral white (GroomWhite with GroomWarm of SnowLit's warmth): the smooth corduroy reflects more than wind-roughened powder,
        /// but the same snow; a cream swath reads as sand or a road.</summary>
        public const float GroomLift = 0.22f, GroomBright = 0.45f, GroomWarm = 0.33f;
        public static readonly float3 GroomWhite = new float3(250f, 250f, 250f);

        /// <summary>Swath edges on open snow: a groomed run is a slightly raised smooth ribbon, so its edge turned from the sun throws a
        /// soft cool berm shadow (BermMul at BermStrength, up to BermPx pixels) and its edge toward the sun catches a warm highlight.</summary>
        public const float BermStrength = 0.75f, BermPx = 3f, EdgeHighlight = 0.55f;
        /// <summary>The cool edge line on the lee side of a groomed swath: EdgeLine more berm on the first pixel, at
        /// EdgeLineShade of it in the face's shade (the run must read to its end on open snow).</summary>
        public const float EdgeLine = 0.6f, EdgeLineShade = 0.5f;
        public static readonly float3 BermMul = new float3(0.80f, 0.85f, 0.96f);

        /// <summary>Cast shadow as a multiply layer over the painted form: the sky's blue only (shadow / lit snow per channel), lighter where
        /// lit snow across the way bounces light in.</summary>
        public static readonly float3 CastMul = new float3(0.50f, 0.58f, 0.80f), CastMulBounce = new float3(0.66f, 0.72f, 0.90f);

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
        /// <summary>Snow on faces turned toward the sun but not groomed: bright and neutral (wind-roughened powder scatters the sun's
        /// warmth into the sky's blue). Ungroomed snow stops here: the warm SnowLit above it is for groomed snow, so a run on a sunlit
        /// face still reads.</summary>
        public static readonly float3 SnowBright = new float3(236f, 235f, 236f);
        /// <summary>Flat open snow in sun: the value budget's toned cool white (sun + a large share of blue sky light), never paper white.</summary>
        public static readonly float3 SnowToned = new float3(223f, 229f, 241f);
        /// <summary>Snow at grazing sun: the sun's share low, the sky's share high: a cool light gray-lavender.</summary>
        public static readonly float3 SnowMid = new float3(204f, 213f, 235f);
        /// <summary>Snow at a near-grazing sun: mostly sky light, a pale blue-lavender (the first shade wash).</summary>
        public static readonly float3 SnowShade = new float3(170f, 185f, 222f);
        /// <summary>Snow in core shadow: lit by the blue sky dome only (~10,000 K): saturated mid blue.</summary>
        public static readonly float3 SnowShadow = new float3(104f, 128f, 190f);
        /// <summary>Snow in shadow that faces lit snow: sky + bounce from the sunlit slope opposite: a lighter, warmer lavender.</summary>
        public static readonly float3 SnowReflect = new float3(166f, 176f, 218f);
        /// <summary>The forest as a mass (painted first, under the strokes): a stand seen from above is mostly needles in each other's
        /// shade, so a dark cool blue-green; MassSun where the canopy faces the sun. Darker than any stroke's lit side.</summary>
        public static readonly float3 MassShade = new float3(18f, 32f, 38f), MassSun = new float3(88f, 114f, 78f);
        /// <summary>Conifer stroke keys by canopy light (0 a stand's shade flank .. 1 its sunlit flank): spruce needles reflect little
        /// and mostly green; in shade only the blue sky lights them, in sun they warm toward olive. Muted, not grass green.</summary>
        public static readonly float3 ConiferDark = new float3(16f, 30f, 38f), ConiferMid = new float3(38f, 62f, 52f), ConiferLit = new float3(78f, 104f, 62f);
        /// <summary>Snow caught on branches (lit snow, a little grayer: small facets in the foliage's shade).</summary>
        public static readonly float3 BranchSnow = new float3(236f, 239f, 246f);
        /// <summary>The painting's stand calibration (trees per hectare after the ForestBlurM blur): a painted tree is drawn larger than
        /// its crown (TreePx), so crowns close at a lower density than the trail map's ForestFullPerHa (100). Measured on the real
        /// Corwen export: its mixed stands sit at 40-80 / ha, which the map's 33-100 calibration left at cover 0.1-0.6.</summary>
        public const float StandEdgePerHa = 20f, StandFullPerHa = 60f;
        public static float StandCover(float perHa) => math.smoothstep(StandEdgePerHa, StandFullPerHa, perHa);
        /// <summary>The forest mass (dark canopy fill) from the blurred density of conifers plus MassBroadleafWeight per broadleaf
        /// (trees / ha): a painted map shows timber as a dark mass the trails are cut from, and the game's mixed stands are too thin
        /// for the strokes alone to close up (Corwen 40-80 / ha). A bare hardwood stand barely counts: it stays a gray veil over snow.</summary>
        public const float MassEdgePerHa = 8f, MassFullPerHa = 30f, MassBroadleafWeight = 0.6f;
        public const int MassBlurPasses = 3;
        public static float MassCover(float perHa) => math.smoothstep(MassEdgePerHa, MassFullPerHa, perHa);
        /// <summary>The density the mass reads (trees per cell, blurred): every conifer, and the broadleaves of a mixed stand at
        /// MassBroadleafWeight once its conifer share reaches MassMixedShare (a pure hardwood stand stays a veil over snow).</summary>
        public static float MassDensity(float conifers, float broadleaves, float coniferShare) =>
            conifers + broadleaves * MassBroadleafWeight * math.saturate(coniferShare / MassMixedShare);
        public const float MassMixedShare = 0.25f;
        /// <summary>Filler conifer strokes: inside the mass a stand is topped up to FillerPerHa x cover painted conifers (stable hash
        /// positions), so a thin game forest still reads as closed timber.</summary>
        public const float FillerPerHa = 110f, FillerFromCover = 0.55f;
        /// <summary>Foreground framing groups (view-only): each spans FgGroupScreen of the image width to either side of its anchor, the
        /// anchor FgBelowM (m) toward the viewer from the ground at FgRow of the height, clumps of FgClumpM radius, trees FgTreeScale x their
        /// mid-ground size at canopy light FgLight (the darkest keys).</summary>
        public const float FgGroupScreen = 0.07f, FgRow = 0.93f, FgBelowM = 15f, FgClumpM = 22f, FgTreeScale = 2.7f, FgLight = 0.12f;
        /// <summary>Groomed swath shape: the edge feathers over SwathFeatherM (m) with a ragged fine-noise edge of SwathRaggedM, the
        /// width swells and narrows by SwathWidthVar of the half width along the run, and an open end fades over SwathEndFadeM
        /// past the last point (square, never a round cap where a run meets a lift or another run). Small values: the edges read as a steady hand.</summary>
        public const float SwathFeatherM = 7f, SwathRaggedM = 1.5f, SwathWidthVar = 0.08f, SwathEndFadeM = 18f;
        /// <summary>A bare broadleaf stand from afar: a cool shadow-violet value change on the snow (the twig shade: the snow's own value
        /// times WashDarken, tinted by WashTint, which keeps luma), from stand cover StandWashFrom with a noisy
        /// edge, at WashAlpha. Only BroadleafDrawShare of the stand's trees are drawn on it (PaintFan), each moved up to
        /// BroadleafJitterM (m) so the game's placement rows never show.</summary>
        public static readonly float3 WashTint = new float3(0.97f, 0.96f, 1.10f);
        public const float WashDarken = 0.86f, WashAlpha = 0.7f, StandWashFrom = 0.3f, BroadleafDrawShare = 0.25f, BroadleafJitterM = 6f;
        /// <summary>Bare bark seen against snow: a gray-brown trunk and twig fan (PaintFan).</summary>
        public static readonly float3 FanInk = new float3(92f, 82f, 84f);
        /// <summary>Tree shadow on snow: a multiply that leaves only the sky's blue (shadow snow / lit snow per channel).</summary>
        public static readonly float3 TreeShadowMul = new float3(0.60f, 0.68f, 0.86f);
        /// <summary>Sky: zenith and horizon of a clear winter sky (Rayleigh: deep blue up high, pale at the horizon).</summary>
        public static readonly float3 SkyZenith = new float3(96f, 138f, 196f), SkyHorizon = new float3(214f, 226f, 238f);
        /// <summary>The sky just above the ridge line: forward scatter of the low sun warms the haze a little.</summary>
        public static readonly float3 SkyWarm = new float3(238f, 230f, 222f);
        /// <summary>Cumulus: sunlit tops near white, flat bases in their own shade (sky blue-gray).</summary>
        public static readonly float3 CloudLit = new float3(250f, 250f, 252f), CloudShade = new float3(192f, 201f, 222f);
        /// <summary>The far ranges as backdrop planes (value 0.55-0.70): mid-value blue-violet near, lighter with distance (aerial
        /// perspective), white only on facets turned to the sun, dark blue-green forest bands on the lower flanks. They exist to push the
        /// white resort forward.</summary>
        public static readonly float3 BackNear = new float3(134f, 150f, 194f), BackFar = new float3(172f, 186f, 218f);
        public static readonly float3 BackSun = new float3(196f, 204f, 230f), BackForest = new float3(66f, 86f, 104f);
        /// <summary>The backdrop's haze: the air between the resort and the ranges, a mid-light blue (lighter than the planes, darker than
        /// the resort's lit snow, so the hero mountain keeps its silhouette).</summary>
        public static readonly float3 BackHaze = new float3(170f, 184f, 216f);
        /// <summary>Synthesized distant ridges (a view with no real far range: fewer than SynthNeedShare of the silhouette columns show
        /// terrain beyond the resort): the far layer's crest sits SynthFarLift..+SynthFarAmp of the height above the silhouette's
        /// 30th-percentile row, the near layer SynthNearLift..+SynthNearAmp (three layers, the middle one between).</summary>
        public const float SynthNeedShare = 0.6f, SynthFarLift = 0.045f, SynthFarAmp = 0.085f, SynthNearLift = 0.01f, SynthNearAmp = 0.065f;
        public const int SynthLayers = 3;
        public const float SynthSoftEdge = 0.8f;
        /// <summary>A synthesized range pixel: <paramref name="layer"/> 0 far .. SynthLayers - 1 near, <paramref name="x01"/> across
        /// the frame, <paramref name="below"/> 0 at the crest .. 1 at the layer's foot, <paramref name="sunSlope"/> the crest profile's
        /// slope signed toward the sun, measured over a window that widens down the flank (SynthFlankWindow: the small peaks model the
        /// crest, the big flanks the foot, so the lit / shade split runs down from each peak like a spur). Each layer a step darker and
        /// more modeled toward the viewer (at most a third of the resort's contrast), a short haze band only at its foot.
        /// <paramref name="soft"/>: the split is a wide blend, so a broad flank shows no upright edge.</summary>
        public static float3 SynthRidgeColor(int layer, float x01, float below, float sunSlope, uint seed, bool soft, in PanoramaStyle look, float bare = 0f, bool calm = false)
        {
            float lt = layer / (SynthLayers - 1f);
            float3 bas = math.lerp(math.lerp(math.lerp(look.BackFar, look.Summer.BackFar, bare), look.SkyHorizon, 0.3f), math.lerp(look.BackNear, look.Summer.BackNear, bare) * 0.94f, lt);
            float con = math.lerp(0.07f, 0.16f, lt);
            float wob = (Noise(x01 * 30f + below * 2f, layer * 3.7f, seed + 11u) - 0.5f) * 0.2f;
            if (calm)
            {
                // low hills in the haze: one wash each, a little lighter to the sun, no peaks and no folds
                float3 hill = math.lerp(bas * (1f - 0.10f * lt), bas * 1.05f, math.smoothstep(-1.2f, 1.2f, sunSlope * 14f + wob));
                return math.lerp(hill, math.lerp(look.BackHaze, look.SkyHorizon, 0.55f), 0.22f + 0.5f * math.smoothstep(0.1f, 1f, below));
            }
            float edge = soft ? SynthSoftEdge : 0.12f;
            float lit = math.smoothstep(-edge, edge, sunSlope * 14f + wob);
            float3 shade = bas * (1f - con * new float3(1.15f, 1f, 0.55f)), litC = math.lerp(bas, math.lerp(look.BackSun, look.Summer.BackSun, bare), math.saturate(con * 3.2f));
            float3 c = math.lerp(shade, litC, lit);
            // snow on the crest of the lit flank (a painter's light edge), fading within the top tenth
            c = math.lerp(c, math.lerp(litC, new float3(240f, 242f, 248f), 0.45f), 0.6f * lit * (1f - bare) * (1f - math.smoothstep(0.02f, 0.12f, below)));
            // the haze band at the foot (the air in the valley before the next layer)
            return math.lerp(c, math.lerp(look.BackHaze, look.SkyHorizon, 0.4f), 0.75f * math.smoothstep(0.5f, 1f, below));
        }

        /// <summary>The flank window of SynthRidgeColor in frame widths: SynthFlankWindow.x at the crest, + .y x below.</summary>
        public static readonly float2 SynthFlankWindow = new float2(0.004f, 0.05f);

        /// <summary>The crest of a calm hill layer 0..1 (the Overview's mountain): long soft waves.</summary>
        public static float CalmRidgeProfile(float x01, int layer, uint seed) =>
            0.72f * Noise(x01 * (1.7f + 0.9f * layer) + 3f * layer, layer * 3.1f, seed) + 0.22f * Noise(x01 * 5.3f, layer * 3.1f + 1.7f, seed + 7u) + 0.06f * Noise(x01 * 23f, layer + 0.5f, seed + 13u);

        /// <summary>A synthesized ridge's crest height 0..1 at x01 across the frame: ridged noise (peaks, not dunes) plus a finer octave.</summary>
        public static float SynthRidgeProfile(float x01, int layer, uint seed)
        {
            float a = Noise(x01 * (3.2f + layer), layer * 3.1f, seed), b = Noise(x01 * 11f, layer * 3.1f + 1.7f, seed + 7u);
            float ridged = 1f - math.abs(2f * a - 1f);
            return math.saturate(ridged * ridged * 0.75f + b * 0.3f);
        }
        /// <summary>A cool cloud-shadow wash over the frame's foreground (the bottom ForegroundShare and the lower corners): a painter's
        /// device that sends the eye up the mountain.</summary>
        public static readonly float3 ForegroundMul = new float3(0.84f, 0.88f, 0.97f);
        public const float ForegroundShare = 0.12f;
        /// <summary>Valley haze: haze pools below this height above the local valley floor (m), so each backdrop plane has a crisp top
        /// over a hazy base.</summary>
        public const float ValleyHazeM = 280f;
        /// <summary>Aerial perspective: distant ground fades toward the horizon sky.</summary>
        public static readonly float3 Haze = new float3(196f, 211f, 233f);
        /// <summary>Buildings: stained timber walls (lit / shade), a snow roof (lit / shade), the eave line, tungsten window light (~2700 K).</summary>
        public static readonly float3 WallLit = new float3(170f, 116f, 76f), WallShade = new float3(98f, 66f, 54f);
        /// <summary>A village is not one stain: each building takes one of four timber finishes by hash (the default brown, a barn
        /// red, a weathered gray, a dark ochre), all mid-value so the snow roofs stay the brightest shapes. The shade side keeps
        /// the default lit-to-shade ratio plus a little sky blue.</summary>
        public static float3 WallStain(uint seed)
        {
            uint k = (uint)(Hash01(seed * 7919u + 17u) * 4f);
            return k == 0u ? WallLit : k == 1u ? new float3(158f, 82f, 64f) : k == 2u ? new float3(150f, 140f, 128f) : new float3(164f, 128f, 70f);
        }
        public static float3 WallShadeOf(float3 lit) => lit * new float3(0.58f, 0.57f, 0.66f) + new float3(0f, 0f, 4f);
        /// The shaded roof stays at luma 200 or more: a snow roof is the brightest thing in a village, its shade side a light blue, never
        /// the value of the shaded slope around it (else the building sinks into the hill).
        public static readonly float3 RoofLit = new float3(250f, 249f, 246f), RoofShade = new float3(192f, 204f, 232f);
        public static readonly float3 Eave = new float3(66f, 50f, 46f), WindowLight = new float3(255f, 208f, 122f);
        /// <summary>Window glass by day: a dark tick that mirrors the shade (1 x 2 px); WindowWarmShare of them show a warm light.</summary>
        public static readonly float3 WindowGlass = new float3(40f, 42f, 58f);
        public const float WindowWarmShare = 0.2f, WindowSpacingPx = 4.5f;
        /// <summary>Lift steel: rope and towers, near black with a little sky blue.</summary>
        public static readonly float3 LiftSteel = new float3(40f, 38f, 46f);
        /// <summary>Building scale on the map (a map exaggerates buildings so they read): the lodge 2.4x, huts and stations 2.2x in
        /// footprint; heights a little less (a tall block would hide the trail behind it).</summary>
        public const float LodgeScale = 2.4f, HutScale = 2.2f, HeightShareOfScale = 0.72f;
        /// <summary>The exaggeration stops at a painted longest side of LodgeCapM / HutCapM (m): a big lodge or a lot-sized house
        /// (prefab bounds are the lot) is already big enough, and a village of 3x houses would bury the base area.</summary>
        public const float LodgeCapM = 110f, HutCapM = 40f;
        /// <summary>Dead trees (Tree.m_State dead): only DeadKeep of them painted, as bare gray snags; a ghost stand painted in
        /// full would gray the forest, and leaving them all out would hide what the player sees in game.</summary>
        public const float DeadKeep = 0.35f;
        public const int DeadState = 8;

        /// <summary>The exaggeration factor for a footprint whose longest side is <paramref name="maxSideM"/>.</summary>
        public static float BuildingExaggeration(float maxSideM, bool lodge) =>
            math.max(1f, math.min(lodge ? LodgeScale : HutScale, (lodge ? LodgeCapM : HutCapM) / math.max(maxSideM, 1f)));
        /// <summary>The neighbor cap on the exaggeration: a building's painted footprint stays within NeighborAreaRatio x the median
        /// painted footprint of its neighbors within NeighborM (m), never below true size.</summary>
        public const float NeighborAreaRatio = 2.5f, NeighborM = 200f;
        public static float NeighborCappedK(float k, float trueAreaM2, float neighborMedianAreaM2) =>
            math.max(1f, math.min(k, math.sqrt(NeighborAreaRatio * neighborMedianAreaM2 / math.max(trueAreaM2, 1f))));
        /// <summary>The spacing cap: two painted footprints keep a gap of at least max(SpacingGapM, SpacingGapShare x the smaller
        /// painted side) along the line between their centers. Buildings never move: the exaggeration k shrinks (never below 1, true size).
        /// SpacingPasses full passes over all pairs (one pass already settles every pair, a shrink never opens a gap).</summary>
        public const float SpacingGapM = 6f, SpacingGapShare = 0.25f;
        public const int SpacingPasses = 2;

        /// <summary>The half extent (m) of a w x d footprint at yaw angDeg along the unit direction u (the renderer's convention: the
        /// x axis (cos a, -sin a), the z axis (sin a, cos a)).</summary>
        public static float HalfExtentAlong(float2 u, float w, float d, float angDeg)
        {
            float a = math.radians(angDeg), c = math.cos(a), s = math.sin(a);
            return math.abs(u.x * c - u.y * s) * w * 0.5f + math.abs(u.x * s + u.y * c) * d * 0.5f;
        }

        /// <summary>The gap two painted footprints keep (m), from the shorter painted sides sideA and sideB.</summary>
        public static float SpacingGap(float sideA, float sideB) => math.max(SpacingGapM, SpacingGapShare * math.min(sideA, sideB));

        /// <summary>One pair of the spacing cap: building A (center pa, true size wa x da, yaw angA, painted k ka) against B. A fixed B (a
        /// lift station, or any painted size that does not shrink) keeps its k. Returns the new (ka, kb): never above the old, never below 1.</summary>
        public static float2 SpacingPair(float2 pa, float wa, float da, float angA, float ka, float2 pb, float wb, float db, float angB, float kb, bool fixedB)
        {
            float2 dv = pb - pa;
            float dist = math.length(dv);
            float2 u = dist > 1e-3f ? dv / dist : new float2(1f, 0f);
            float hA = HalfExtentAlong(u, wa, da, angA), hB = HalfExtentAlong(u, wb, db, angB);
            float avail = dist - SpacingGap(math.min(wa, da) * ka, math.min(wb, db) * kb);
            if (ka * hA + kb * hB <= avail)
                return new float2(ka, kb);
            if (fixedB)
                return new float2(math.min(ka, math.max(1f, (avail - kb * hB) / math.max(hA, 1e-3f))), kb);
            float s = avail / math.max(ka * hA + kb * hB, 1e-3f);
            float na = math.max(1f, ka * s), nb = math.max(1f, kb * s);
            if (na * hA + nb * hB > avail)
            {
                if (na <= 1f)
                    nb = math.max(1f, (avail - hA) / math.max(hB, 1e-3f));
                else if (nb <= 1f)
                    na = math.max(1f, (avail - hB) / math.max(hA, 1e-3f));
            }
            return new float2(math.min(ka, na), math.min(kb, nb));
        }

        /// <summary>The base pad: packed, plowed snow around a building (a little warm and gray), drawn as two soft rings.</summary>
        public static readonly float3 PadSnow = new float3(226f, 221f, 214f), PadBare = new float3(196f, 184f, 152f);
        public const float PadGrow = 1.8f, PadAlpha = 0.30f;
        /// <summary>A building's cast shadow on the snow (multiply, the same blue as tree shadows, a little lighter).</summary>
        public static readonly float3 BuildingShadowMul = new float3(0.62f, 0.70f, 0.88f);
        /// <summary>Lift lines in the painting: towers stand TowerM above the ground (capped at TowerCapPx per 1024 px of image
        /// width), the rope sags RopeSag of each span between supports, a thin line at RopeAlpha (the readable lift line is the
        /// label layer's job).</summary>
        public const float TowerM = 12f, TowerCapPx = 14f, RopeSag = 0.025f, RopeWidthPx = 0.8f, RopeAlpha = 0.7f, TowerArmM = 2.6f;

        /// <summary>The rope height between two supports (heights <paramref name="h0"/>, <paramref name="h1"/>, span
        /// <paramref name="spanM"/>) at <paramref name="u"/> 0..1: the straight chord minus a parabolic sag.</summary>
        public static float RopeHeight(float h0, float h1, float spanM, float u) =>
            math.lerp(h0, h1, u) - 4f * u * (1f - u) * RopeSag * spanM;

        // ---- forest constants --------------------------------------------------------------------------------------------------------

        /// <summary>Tree strokes are drawn larger than true scale (painters do: a true 15 m spruce is 4-8 px on a 1024 px map). The size
        /// floor keeps a far or small tree a readable stroke; strokes shrink with depth (the painter's own distance cue,
        /// and the floor itself drops by a quarter toward the back).</summary>
        public const float TreeScale = 1.5f, TreeMinPx = 4.5f, TreeMaxPx = 22f, TreeDepthShrink = 0.4f;

        /// <summary>A swath is cleared a little wider than true (half width x TrailClearScale + TrailClearPadM) so it survives the enlarged
        /// tree strokes at its edges (painters widen runs too).</summary>
        public const float TrailClearScale = 1.25f, TrailClearPadM = 5f;

        /// <summary>Conifer stroke: base half width as a share of the height, tiers of branches (the zigzag of one wet brush stroke).</summary>
        public const float ConiferWidth = 0.36f;

        /// <summary>Distinct conifer stroke shapes (the look gate LG-3 asks for at least 4): narrow spire, classic spruce, broad drooping
        /// fir, asymmetric (wind-shaped), twin top; plus SnagShare bare dead snags.</summary>
        public const int ConiferArchetypes = 5;
        public const float SnagShare = 0.03f;

        /// <summary>Tree height spread: lognormal with this sigma (stands are uneven-aged); trees on a stand edge grow taller and fuller
        /// (EdgeBoost: more light).</summary>
        public const float HeightSigma = 0.25f, EdgeBoost = 1.15f;

        /// <summary>Inside a closed stand (cover over InteriorCover) the mass carries the trees: draw only the top InteriorTop of each
        /// stroke and skip InteriorSkip of the trees (no stacked-stripe texture, less stroke time).</summary>
        public const float InteriorCover = 0.82f, InteriorTop = 0.6f, InteriorSkip = 0.22f;

        /// <summary>A stand's shadow on the snow beside it reaches StandShadowM (a mean tree height times cot of the sun's altitude).</summary>
        public const float StandShadowM = 24f;

        /// <summary>Height share (0 valley .. 1 summit) from which tree tips carry snow, full at the second value; strokes shrink above
        /// TreeShrinkShare (wind-stunted trees near the tree line).</summary>
        public const float SnowTipFrom = 0.38f, SnowTipFull = 0.75f, TreeShrinkShare = 0.55f;

        /// <summary>Forest mass strength under a closed canopy (TrailMapRules.ForestShares cover = 1).</summary>
        public const float FloorAlpha = 0.90f;

        /// <summary>Trees kept inside a trail swath, by trail kind (the map shows trails as cut; glades keep their thinned stand).</summary>
        public const float KeepGroomed = 0f, KeepNatural = 0.05f, KeepGlade = 0.38f, KeepBowl = 0f;

        // ---- trail swath styles, not run kinds (TrailRules.Trail*, plus Glade for the panorama's input; the map's TRAIL_KIND has no glade yet) ------------------

        public const byte SwathNone = 0, SwathGroomed = 1, SwathNatural = 2, SwathCatTrack = 3, SwathBowl = 4, SwathGlade = 5;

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
            /// <summary>The depth (m) the pitch takes from Phi1 to Phi2 behind the resort (BackRampM; shorter in a flat view).</summary>
            public float RampM;
            public float Scale, ColCenter, RowBase;
            public int Width, Height;
            /// <summary>The sun's side: -1 behind the left shoulder, +1 behind the right (picked per view: more trail length in sun).</summary>
            public float SunSign;
            /// <summary>The squeeze (PanoramaFraming.Squeeze): past a knee the ground is drawn at the kept scale, eased in over EaseU / EaseL
            /// (m); a kept scale of 0 = no squeeze there. KneeL0 / KneeL1: the left and the right side.</summary>
            public float KneeU, KeepU, EaseU, KneeL0, KeepL0, KneeL1, KeepL1, EaseL;
            /// <summary>How far (m of screen-up) the front edge drops below its true place (PanoramaFraming.FrontShort), 0 at DA.</summary>
            public float FrontDrop;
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
                RampM = BackRampM,
                HRef = hRef,
                Scale = 1f,
                SunSign = -1f,
            };
            return v;
        }

        public static float DepthOf(in View v, float x, float z) => (x - v.Center.x) * v.Fwd.x + (z - v.Center.y) * v.Fwd.y;

        public static float LateralOf(in View v, float x, float z) => (x - v.Center.x) * v.Right.x + (z - v.Center.y) * v.Right.y;

        /// <summary>The screen column of a lateral value, and the lateral value of a screen column.</summary>
        public static float ColOf(in View v, float l) => v.ColCenter + PanoramaFraming.SideOf(v, l) * v.Scale;

        public static float LateralAt(in View v, float col) => PanoramaFraming.SideFrom(v, (col - v.ColCenter) / v.Scale);

        public static float2 WorldOf(in View v, float l, float d) => v.Center + v.Right * l + v.Fwd * d;

        /// <summary>The progressive pitch (radians): Phi0 up to the resort's front, easing to Phi1 at its back, then to Phi2 over BackRampM.</summary>
        public static float PhiAt(in View v, float d)
        {
            float t1 = math.smoothstep(v.DA, math.max(v.DB, v.DA + 1f), d);
            float t2 = math.smoothstep(v.DB, v.DB + v.RampM, d);
            float phi = v.Phi0 + (v.Phi1 - v.Phi0) * t1 + (v.Phi2 - v.Phi1) * t2;
            float past = d - (v.DB + v.RampM);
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
                fTab.Set(i, v.FrontDrop > 0f && d < v.DA ? f - v.FrontDrop * math.pow((v.DA - d) / (v.DA - v.DMin), 2f) : f);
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
            PanoramaFraming.UpwardOf(v, RawUpOf(ref fTab, ref cTab, v, d, h));

        /// <summary>UpOf before the view's squeeze (the frame step measures with it).</summary>
        public static float RawUpOf<T>(ref T fTab, ref T cTab, in View v, float d, float h) where T : struct, TrailMapRules.IFloatGrid =>
            Tab(ref fTab, v, d, true) + Tab(ref cTab, v, d, false) * (h - v.HRef);

        /// <summary>A world point to the screen: (column, row, depth). Pixel centers sit at integer + 0.5.</summary>
        public static float3 Project<T>(ref T fTab, ref T cTab, in View v, float x, float z, float h) where T : struct, TrailMapRules.IFloatGrid
        {
            float d = DepthOf(v, x, z);
            return new float3(ColOf(v, LateralOf(v, x, z)), v.RowBase - UpOf(ref fTab, ref cTab, v, d, h) * v.Scale, d);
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
            float l = LateralAt(v, col + 0.5f);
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

        /// <summary>The direction to the sun (x, y up, z) for a view azimuth: SunOffDeg off the view axis on the side
        /// <paramref name="sign"/> (-1 left, +1 right), SunAltDeg up.</summary>
        public static float3 SunDir(float viewAzDeg, float sign)
        {
            float a = math.radians(viewAzDeg + (sign < 0f ? -SunOffDeg : SunOffDeg)), e = math.radians(SunAltDeg);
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

        /// <summary>One light-map cell (LightCell).</summary>
        public struct LightSample
        {
            /// <summary>Form light: Lambert of the local and the wide normal as a tone around ToneFlat (0 core shadow .. 1 full sun).</summary>
            public float Tone;
            /// <summary>Cast shadow: 1 in sun .. 0 in the shadow of terrain toward the sun (soft edge).</summary>
            public float Lit;
            /// <summary>Ambient openness: 1 open .. 0 deep gully (slope-compensated: a planar slope is open).</summary>
            public float Open;
            public float SlopeDeg;
            /// <summary>Reflected light 0..1: a face turned from the sun that sees lit snow and open sky.</summary>
            public float Bounce;
            /// <summary>The downhill vector in plan (x, z; length = the slope's tangent, 0 on flat ground).</summary>
            public float2 Fall;
        }

        /// <summary>Direct light of a sample: the form tone with the cast shadow (ShadowKeep of it in shadow).</summary>
        public static float Direct(in LightSample l) => l.Tone * math.lerp(ShadowKeep, 1f, l.Lit);

        /// <summary>One light-map cell at (x, z): normals from <paramref name="span"/> and WideSpanM, Lambert as a tone, slope-compensated
        /// ambient occlusion (the horizon above the local tangent plane, so only real concavities occlude), a soft cast shadow (a march
        /// toward the sun) and the reflected light of a face turned away.</summary>
        public static LightSample LightCell<TH>(ref TH hf, float x, float z, float span, float3 sun) where TH : struct, IHeightField
        {
            float h = hf.Height(x, z);
            float3 n = NormalAt(ref hf, x, z, span), nw = NormalAt(ref hf, x, z, WideSpanM);
            float lam = math.max(0f, math.dot(n, sun)), lamW = math.max(0f, math.dot(nw, sun));
            float tone = math.saturate(ToneFlat + ToneGain * (lam - sun.y) + WideGain * (lamW - sun.y));
            float2 grad = new float2(-n.x, -n.z) / math.max(n.y, 0.05f);   // dh/dx, dh/dz
            float occ = 0f;
            for (int a = 0; a < AoDirs; a++)
            {
                float ang = a * (2f * math.PI / AoDirs) + 0.3f;
                float ca = math.cos(ang), sa = math.sin(ang);
                float m = math.max((hf.Height(x + ca * AoR0, z + sa * AoR0) - h) / AoR0,
                          math.max((hf.Height(x + ca * AoR1, z + sa * AoR1) - h) / AoR1, (hf.Height(x + ca * AoR2, z + sa * AoR2) - h) / AoR2));
                m -= grad.x * ca + grad.y * sa;   // above the tangent plane only
                occ += math.atan(math.max(m, 0f)) / (math.PI * 0.5f);
            }
            float open = math.saturate(1f - AoStrength * occ / AoDirs);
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
            float away = math.saturate(-math.dot(math.normalizesafe(new float2(n.x, n.z)), toSun)) * math.saturate(1f - n.y + 0.15f);
            return new LightSample
            {
                Tone = tone,
                Lit = lit,
                Open = open,
                SlopeDeg = math.degrees(math.acos(math.saturate(n.y))),
                Bounce = math.saturate(0.35f + 0.65f * away) * open,
                Fall = -grad,
            };
        }

        // ---- shade ---------------------------------------------------------------------------------------------------------------------

        /// <summary>What the shade pass knows about one ground pixel.</summary>
        public struct Surface
        {
            /// <summary>LightCell's values: form tone, cast-shadow light, openness, slope, reflected light.</summary>
            public float Tone, Lit, Open, SlopeDeg, Bounce;
            /// <summary>Height share 0 valley .. 1 summit of the resort's range.</summary>
            public float HeightShare;
            /// <summary>Forest cover 0..1 (TrailMapRules.ForestShares).</summary>
            public float Cover;
            /// <summary>Stand cover 0..1 over every live tree at full weight (StandCover of the blurred density), and the conifer share
            /// 0..1 of that stand: where the mass is twigs, needles or a mix.</summary>
            public float Stand, ConiferShare;
            /// <summary>Low noise 0..1 (two octaves, 12 and 30 m): the stand edge's scallops.</summary>
            public float Scallop;
            /// <summary>Trail coverage 0..1 by kind (soft edges): groomed (with cat tracks), natural (with glades), bowl.</summary>
            public float Groomed, Natural, Bowl;
            /// <summary>Aerial perspective 0 clear .. 1 horizon haze; Far 0..1 = how much of a backdrop this is; FarDepth 0 the nearest
            /// backdrop plane .. 1 the horizon (BackdropColor).</summary>
            public float Fog, Far, FarDepth;
            /// <summary>Brush noise 0..1 (fall-line aligned, the texture after the wash), fine noise 0..1 (moguls, rock streaks).</summary>
            public float Brush, Fine;
            /// <summary>Fall-line streak noise 0..1 (long down the slope, short across it): warps the wash edges into tongues.</summary>
            public float Streak;
            /// <summary>Screen pixels per world m here (detail that only reads at a scale: moguls).</summary>
            public float PxPerM;
            /// <summary>Canopy light 0..1 (CanopyLight) and the stand shadow 0..1 (cover toward the sun within StandShadowM).</summary>
            public float Canopy, StandShadow;
            /// <summary>Stand thinness 0..1 (Sparse): an open patch of a stand shows snow between the crowns.</summary>
            public float Sparse;
            /// <summary>The rock of a steep face (PanoramaRocks).</summary>
            public PanoramaRocks.Rock Rock;
            /// <summary>Water: coverage 0..1 (WaterCover of the depth: the soft shore), the open share 0 frozen still water .. 1 open
            /// (flowing, sea; WaterOpenShare), the depth tint 0 shore .. 1 deep (WaterDeepShare), the wind streaks on ice 0..1 and the light
            /// streaks on open water 0..1 (WaterStreaks), and the view depth share 0 front .. 1 back of the resort (open water's gradient).
            /// All 0 on dry ground: GroundColor paints no water.</summary>
            public float Water, WaterOpen, WaterDeep, WindStreak, Glint, WaterFar;
            /// <summary>Without snow (PanoramaSummer; Bare 0 = snow, the rest is not read then): the meadow noise 0..1, the leaves (PanoramaState.Fall) and
            /// the resort's height range (m).</summary>
            public float Bare, Meadow, Fall, RangeM;
        }

        /// <summary>Fall-line frames: the fall direction snapped to the two nearest of FallSectors directions, (u, v) across / down
        /// the slope in each, and the blend weight <paramref name="t"/> toward the second. A texture sampled in both and blended follows
        /// the fall line without the scramble a per-pixel rotation gives far from the origin.</summary>
        public static void FallFrames(float x, float z, float2 fall, out float u0, out float v0, out float u1, out float v1, out float t)
        {
            float a = math.atan2(fall.y, fall.x) / (2f * math.PI) * FallSectors;
            float a0 = math.floor(a);
            t = math.smoothstep(0f, 1f, a - a0);
            float r0 = a0 / FallSectors * 2f * math.PI, r1 = (a0 + 1f) / FallSectors * 2f * math.PI;
            float2 f0 = new float2(math.cos(r0), math.sin(r0)), f1 = new float2(math.cos(r1), math.sin(r1));
            u0 = x * f0.y - z * f0.x;
            v0 = x * f0.x + z * f0.y;
            u1 = x * f1.y - z * f1.x;
            v1 = x * f1.x + z * f1.y;
        }
        public const float FallSectors = 16f;

        /// <summary>Soft posterize: <paramref name="t"/> 0..1 into Washes flat washes joined by soft brush edges.</summary>
        public static float Wash(float t, in PanoramaStyle look)
        {
            float f = math.saturate(t) * Washes;
            float i = math.min(math.floor(f), Washes - 1);
            return (i + math.smoothstep(look.WashLo, look.WashHi, f - i)) / Washes;
        }

        /// <summary>The line of pigment where a wash dried: 1 on the dark side of the step between two washes, 0 inside a wash. Only the shadow
        /// washes have one: on sunlit snow the lines would read as contours.</summary>
        private static float WashRim(float t)
        {
            float f = math.saturate(t) * Washes;
            f -= math.floor(f);
            return math.smoothstep(0.2f, 0.36f, f) * (1f - math.smoothstep(0.38f, 0.62f, f)) * (1f - math.smoothstep(0.44f, 0.56f, t));
        }

        /// <summary>The snow color for a tone (0 core shadow .. 1 full sun) and its reflected light, one stop per wash: shadow (blue,
        /// lifted toward lavender by the bounce) 0, shade 0.2, mid 0.4, toned (flat open snow) 0.6, bright (faces to the sun) 0.8, lit
        /// (groomed in sun, crests) 1.</summary>
        public static float3 SnowColor(float tone, float bounce, in PanoramaStyle look)
        {
            float3 shadow = math.lerp(look.SnowShadow, look.SnowReflect, math.saturate(bounce));
            float t = math.saturate(tone) * 5f;
            if (t < 1f)
                return math.lerp(shadow, look.SnowShade, t);
            if (t < 2f)
                return math.lerp(look.SnowShade, look.SnowMid, t - 1f);
            if (t < 3f)
                return math.lerp(look.SnowMid, look.SnowToned, t - 2f);
            if (t < 4f)
                return math.lerp(look.SnowToned, look.SnowBright, t - 3f);
            return math.lerp(look.SnowBright, look.SnowLit, t - 4f);
        }

        /// <summary>The painted ground color of one pixel. Order: form tone (with AO and the fall-line warp) -> wash -> groomed one wash
        /// lighter -> snow ramp -> warm groomed in sun -> cast shadow multiply -> gully -> micro texture (after the wash, so it never
        /// posterizes into blotches) -> rock -> forest floor -> backdrop -> haze.</summary>
        public static float3 GroundColor(in Surface s, in PanoramaStyle look)
        {
            float groom = math.saturate(s.Groomed);
            float open = math.lerp(s.Open, 1f, 0.6f * groom);
            float form = s.Tone * (0.72f + 0.28f * open);
            form += (form - ToneFlat) * look.Contrast;
            float steep = math.smoothstep(3f, 14f, s.SlopeDeg);
            form += (s.Streak - 0.5f) * 2f * WarpTone * (0.35f + 0.65f * steep) * (1f - 0.7f * groom);
            // on a steep face the washes run into each other: hard steps there look like a jigsaw between the rocks
            float run = 0.65f * math.smoothstep(34f, 48f, s.SlopeDeg) * (1f - groom);
            float w = math.min(1f, math.min(math.lerp(Wash(form, look), math.saturate(form), run), 0.8f + 0.2f * groom) + groom * GroomLift);
            float lit = math.smoothstep(0.3f, 0.7f, s.Lit);
            float3 c = SnowColor(w, s.Bounce * (0.6f + 0.4f * open), look);
            c = math.lerp(c, math.lerp(look.GroomWhite, look.SnowLit, GroomWarm), GroomBright * groom * lit * math.smoothstep(0.4f, 0.7f, w));
            // in cast shadow groomed snow stays lighter (its smooth surface mirrors more of the sky)
            c *= math.lerp(new float3(1f), math.lerp(look.Cast, look.CastBounce, math.saturate(s.Bounce + 0.4f * groom)), 1f - lit);
            if (look.Rim > 0f)
                c *= 1f - look.Rim * math.max(WashRim(form) * (1f - run) * (1f - groom), 3f * lit * (1f - lit));
            // gullies: AO pulls toward the cool shadow (not toward black)
            c = math.lerp(math.lerp(look.SnowShadow, c, 0.6f), c, open);
            // micro texture after the wash, along the fall line; moguls only where they read (1.5 px per m and up)
            c *= 1f + (s.Brush - 0.5f) * look.Micro * (1f - 0.7f * groom);
            c *= 1f - s.Natural * math.smoothstep(0.62f, 0.9f, s.Fine) * 0.08f * math.smoothstep(1.2f, 1.8f, s.PxPerM);
            if (s.Bare > 0f)
                c = math.lerp(c, PanoramaSummer.Ground(s, w, lit, groom, open, look), s.Bare);
            c = PanoramaRocks.Paint(c, s.Rock, lit, groom, look);
            // the stand shadow on the snow beside a stand (one multiply, serrated by the caller), then the forest mass under the strokes
            c *= math.lerp(new float3(1f), math.lerp(look.TreeShadow, look.Summer.TreeShadow, s.Bare), 0.85f * (1f - 0.35f * groom) * math.saturate(s.StandShadow) * math.smoothstep(0.3f, 0.7f, s.Lit) * (1f - s.Far));
            // a hard, serrated stand edge (the noise offsets make the outline, the narrow threshold keeps it crisp: a soft ramp on a
            // blurred cover reads as a gray-green fog around every stand), and a full floor inside (no pale pools)
            float floor = math.smoothstep(MassEdgeLo - look.StandSoft, MassEdgeHi + look.StandSoft, s.Cover + (s.Fine - 0.5f) * 0.18f + (s.Scallop - 0.5f) * 0.3f) * FloorAlpha * (1f - SparseFloor * s.Sparse) * (1f - groom) * (1f - 0.7f * s.Far);
            c = math.lerp(c, ForestMass(s.Canopy, look) * math.lerp(new float3(1f), look.Summer.Fir, s.Bare) * (1f - 4f * look.Rim * floor * (1f - floor)), floor);
            // a bare broadleaf stand: snow in light shade (no ground fill: brown ground says "no snow"); the hatching is a stroke
            // soft and uneven: a wash, not a decal (a hard warm patch reads as sand or mud)
            float veil = math.smoothstep(StandWashFrom - 0.05f, StandWashFrom + 0.2f, s.Stand + (s.Scallop - 0.5f) * 0.25f + (s.Fine - 0.5f) * 0.08f)
                         * (0.7f + 0.6f * s.Scallop) * (1f - floor) * (1f - groom) * (1f - s.Far);
            float luma = 0.299f * c.x + 0.587f * c.y + 0.114f * c.z;
            c = math.lerp(c, WashTint * (luma * WashDarken), WashAlpha * veil * (s.Fall > 1.5f ? 1f : 1f - s.Bare));
            if (s.Bare > 0f)
            {
                // in leaf the stand is closed: one mass with a crisp edge, as the conifers'
                float leaf = math.smoothstep(StandWashFrom - 0.03f, StandWashFrom + 0.04f, s.Stand + (s.Scallop - 0.5f) * 0.25f + (s.Fine - 0.5f) * 0.12f);
                c = math.lerp(c, PanoramaSummer.LeafMass(s.Canopy, s.Fall, s.Scallop, look.Summer), leaf * s.Bare * (s.Fall > 1.5f ? 0f : FloorAlpha) * (1f - floor) * (1f - groom) * (1f - s.Far));
            }
            // the backdrop planes, then aerial perspective
            if (s.Far > 0f)
                c = math.lerp(c, BackdropColor(s.Tone * math.lerp(ShadowKeep, 1f, s.Lit), s.FarDepth, s.Cover, look, s.Bare), s.Far);
            // water over the ground (the caller took the forest off it); in the backdrop a flat pale plane of its kind
            if (s.Water > 0f)
            {
                float3 wc = WaterColor(s, look);
                if (s.Far > 0f)
                    wc = math.lerp(wc, math.lerp(BackIce, BackOpenWater, s.WaterOpen), 0.7f * s.Far);
                c = math.lerp(c, wc, math.saturate(s.Water));
            }
            return math.lerp(c, math.lerp(look.Haze, look.BackHaze, s.Far), math.saturate(s.Fog));
        }

        // ---- water -------------------------------------------------------------------------------------------------------------
        // The painting is a winter map (all ground under snow), so still water (lakes, ponds) is frozen: a flat white-blue sheet, snow-white
        // at the shore, bluer inward, a thin cool shoreline and faint wind streaks. Flowing water (rivers) and the sea stay open: blue-gray,
        // darker in front, paler toward the back (the sky's reflection), short light streaks across the view. Never the snow's slope light,
        // brush or crags: the surface is flat.
        // The field holds a water code per cell (PanoField.Water, Scene Field.Water): the depth (m) of still water, minus the depth of open
        // water, 0 dry. The game's heights grid holds the water SURFACE (terrain + depth), so the march draws a flat sheet, not the lake bed.

        /// <summary>Wet ground under WaterMinDepthM (the Plan view's rule, TrailMapRules) is ground; full water from WaterShoreDepthM (m):
        /// the soft shore. The ice is shore-white to WaterShoreDepthM and full blue from WaterDeepM.</summary>
        public const float WaterMinDepthM = TrailMapRules.WaterMinDepthM, WaterShoreDepthM = 1.2f, WaterDeepM = 4f;
        /// <summary>Open water: a cell whose flow speed (WaterUtils.SampleVelocity on the velocity readback, world units per the game's
        /// ToWorldSpace) is at least WaterOpenSpeed, or whose surface lies within SeaBandM (m) of the sea level (a map with a sea).
        /// WaterOpenSpeed is unverified: a bridge check reads the speeds of a lake and a river (the panorama's [cost] line "water").</summary>
        public const float WaterOpenSpeed = 0.5f, SeaBandM = 1.5f;

        /// <summary>The water code of one cell: depth (m) of still water, minus the depth of open water, 0 dry (no depth).</summary>
        public static float WaterCode(float depthM, float speed, float surfaceM, float seaLevelM, bool hasSea)
        {
            if (!(depthM > 0f))
                return 0f;
            bool open = speed >= WaterOpenSpeed || (hasSea && math.abs(surfaceM - seaLevelM) <= SeaBandM);
            return open ? -depthM : depthM;
        }

        /// <summary>Bilinear water between four cell codes: x = depth (m), y = the depth of its open part (so a river mouth in a lake blends
        /// without a dry seam: the sign never averages through 0).</summary>
        public static float2 WaterBilin(float a00, float a10, float a01, float a11, float tx, float tz)
        {
            float d0 = math.abs(a00) + (math.abs(a10) - math.abs(a00)) * tx, d1 = math.abs(a01) + (math.abs(a11) - math.abs(a01)) * tx;
            float o00 = math.max(-a00, 0f), o10 = math.max(-a10, 0f), o01 = math.max(-a01, 0f), o11 = math.max(-a11, 0f);
            float o0 = o00 + (o10 - o00) * tx, o1 = o01 + (o11 - o01) * tx;
            return new float2(d0 + (d1 - d0) * tz, o0 + (o1 - o0) * tz);
        }

        /// <summary>Water coverage 0..1 of a depth (m): the soft shore.</summary>
        public static float WaterCover(float depthM) => math.smoothstep(WaterMinDepthM, WaterShoreDepthM, depthM);

        /// <summary>The open share 0..1 of a WaterBilin sample.</summary>
        public static float WaterOpenShare(float2 w) => w.x > 1e-4f ? math.saturate(w.y / w.x) : 0f;

        /// <summary>The depth tint 0 (shore) .. 1 (deep) of a depth (m).</summary>
        public static float WaterDeepShare(float depthM) => math.smoothstep(WaterShoreDepthM, WaterDeepM, depthM);

        /// <summary>Open water's view gradient 0 (front) .. 1 (half the view's ground depth and beyond): <paramref name="d"/> the pixel's
        /// view depth, <paramref name="dMax"/> the ground's deepest (PanoramaState.DMax).</summary>
        public static float WaterFarShare(float d, float dMax) => math.smoothstep(0f, 0.5f * math.max(dMax, 1f), d);

        /// <summary>The streaks at a ground point: wind streaks on ice (long east-west, world-fixed), light streaks on open water (long across
        /// the view, short along it: lateral 60 m, depth 7 m; shorter ones alias into speckle at the panel's distances).</summary>
        public static void WaterStreaks(in View v, float x, float z, out float wind, out float glint)
        {
            wind = Noise(x / 160f, z / 14f, 61u) * 0.7f + Noise(x / 60f, z / 6f, 62u) * 0.3f;
            glint = Noise(LateralOf(v, x, z) / 60f, DepthOf(v, x, z) / 7f, 63u);
        }

        /// <summary>Ice (display sRGB): shore white with a cool cast, the deep sheet's blue, the wind-blown snow streaks.</summary>
        public static readonly float3 IceEdge = new float3(224f, 233f, 243f), IceCore = new float3(176f, 203f, 228f), IceStreak = new float3(238f, 243f, 249f);
        /// <summary>Open water: the near blue-gray, the far sky reflection, the light streaks.</summary>
        public static readonly float3 OpenNear = new float3(58f, 92f, 124f), OpenFar = new float3(116f, 146f, 180f), OpenGlint = new float3(204f, 219f, 236f);
        /// <summary>The thin shoreline (a multiply just inside the edge) and the shade on water (cast shadow): ice keeps more light than snow
        /// (it mirrors the sky), open water darkens less.</summary>
        public static readonly float3 ShoreMul = new float3(0.78f, 0.84f, 0.93f), IceShadeMul = new float3(0.70f, 0.76f, 0.90f), OpenShadeMul = new float3(0.82f, 0.85f, 0.92f);
        /// <summary>Water in the backdrop: a pale flat plane (ice) or a blue-gray one (sea), under the haze.</summary>
        public static readonly float3 BackIce = new float3(200f, 212f, 234f), BackOpenWater = new float3(132f, 154f, 190f);

        /// <summary>The water color of a pixel before the backdrop blend and the haze (GroundColor blends it by s.Water).</summary>
        public static float3 WaterColor(in Surface s, in PanoramaStyle look)
        {
            float lit = math.smoothstep(0.3f, 0.7f, s.Lit);
            float3 ice = math.lerp(look.IceEdge, look.IceCore, s.WaterDeep);
            ice = math.lerp(ice, IceStreak, 0.45f * math.smoothstep(0.55f, 0.8f, s.WindStreak));
            ice *= math.lerp(new float3(1f), IceShadeMul, 1f - lit);
            float3 open = math.lerp(OpenNear, OpenFar, math.saturate(s.WaterFar));
            open = math.lerp(open, OpenGlint, 0.4f * math.smoothstep(0.66f, 0.86f, s.Glint) * (0.4f + 0.6f * lit));
            open *= math.lerp(new float3(1f), OpenShadeMul, 1f - lit);
            float3 c = math.lerp(ice, open, math.saturate(s.WaterOpen));
            float rim = math.smoothstep(0.25f, 0.55f, s.Water) * (1f - math.smoothstep(0.7f, 0.95f, s.Water));
            return c * math.lerp(new float3(1f), ShoreMul, rim * (0.7f - 0.3f * s.WaterOpen));
        }

        /// <summary>A backdrop pixel: <paramref name="light"/> the direct light (Direct), <paramref name="depth01"/> the plane's depth
        /// share, <paramref name="forest"/> the forest share. Shade facets a step below the base, sun facets toward white.</summary>
        public static float3 BackdropColor(float light, float depth01, float forest, in PanoramaStyle look, float bare = 0f)
        {
            float3 b = math.lerp(math.lerp(look.BackNear, look.BackFar, math.saturate(depth01)), math.lerp(look.Summer.BackNear, look.Summer.BackFar, math.saturate(depth01)), bare);
            float l = light / ToneFlat;   // 1 = flat ground in sun
            float3 c = l < 1f ? math.lerp(b * new float3(0.80f, 0.84f, 0.93f), b, math.smoothstep(0.25f, 0.95f, l))
                              : math.lerp(b, math.lerp(look.BackSun, look.Summer.BackSun, bare), 0.8f * math.smoothstep(1.4f, 1.66f, l));
            return math.lerp(c, math.lerp(look.BackForest, b, 0.55f * math.saturate(depth01)), 0.8f * math.saturate(forest));
        }

        /// <summary>The sky at <paramref name="row01"/> (0 top .. 1 the horizon row): the gradient, the warm band just above the ridges
        /// (<paramref name="aboveRidge"/> 0 at the skyline .. 1 a sixth of the frame above it), and cumulus (<paramref name="cloud"/> 0..1
        /// density, <paramref name="cloudBase"/> 0 lit top .. 1 shaded base); <paramref name="noise"/> 0..1, the clouds' noise, for a sky washed in
        /// unevenly (PanoramaStyle.SkyWash).</summary>
        public static float3 SkyColor(float row01, float aboveRidge, float cloud, float cloudBase, float noise, in PanoramaStyle look)
        {
            float t = math.saturate(row01);
            float3 c = math.lerp(look.SkyZenith, look.SkyHorizon, math.pow(t, 1.4f));
            c = math.lerp(c, look.CloudLit, look.SkyWash * math.smoothstep(0.38f, 0.68f, noise));
            c = math.lerp(c, look.SkyWarm, 0.5f * (1f - math.smoothstep(0f, 0.6f, aboveRidge)));
            return math.lerp(c, math.lerp(look.CloudLit, look.CloudShade, math.saturate(cloudBase)), math.saturate(cloud));
        }

        /// <summary>The painted medium: a paper grain multiply at a pixel (x, y in px; <paramref name="pxScale"/> = image width / 1024).
        /// Two octaves sized in 1024-px units (GrainFinePx, GrainBrushPx; the brush octave stretched along x like a flat brush), so a
        /// 2048 poster scaled to 1024 keeps the same texture; amplitude GrainAmp (fine) and BrushAmp (brush) of the value, never
        /// per-pixel noise.</summary>
        public static float PaperGrain(float x, float y, float pxScale)
        {
            float fx = x / pxScale, fy = y / pxScale;
            float fine = Noise(fx / GrainFinePx, fy / GrainFinePx, 41u) * 0.6f + Noise(fx / (GrainFinePx * 2.3f), fy / (GrainFinePx * 2.3f), 42u) * 0.4f;
            float brush = Noise(fx / (GrainBrushPx * 2.5f), fy / GrainBrushPx, 43u);
            return 1f + (fine - 0.5f) * 2f * GrainAmp + (brush - 0.5f) * 2f * BrushAmp;
        }

        /// <summary>A finished pixel as the paper takes it: the grain, and for wet paint (PanoramaStyle) the pigment that settles in the paper's
        /// hollows, most in the dark washes, washes that dried lighter and darker, and the bare paper around the picture.</summary>
        public static float3 OnPaper(float3 c, int x, int y, int w, int h, float pxScale, in PanoramaStyle look)
        {
            float grain = PaperGrain(x, y, pxScale);
            if (look.Grain <= 0f)
                return math.min(c * grain, 255f);
            float dark = 1f - (0.299f * c.x + 0.587f * c.y + 0.114f * c.z) / 255f;
            float pool = Noise(x / (84f * pxScale), y / (62f * pxScale), 44u) - 0.5f;
            c = math.min(c * (1f + (grain - 1f) * (1f + look.Grain * 2f * dark) - look.Pool * pool * (0.25f + 1.5f * dark)), 255f);
            float edge = math.min(math.min(x, w - 1 - x), math.min(y, h - 1 - y)) / (look.Margin * w);
            if (edge > 2.4f)
                return c;
            // the brush stops short of the sheet's edge, never on a straight line; the wash dries darker there
            float ragged = edge - 1.7f * Noise(x / (34f * pxScale), y / (34f * pxScale), 45u) - 0.22f * Noise(x / (6f * pxScale), y / (6f * pxScale), 46u);
            float paint = math.smoothstep(-0.05f, 0.05f, ragged);
            return math.lerp(look.Paper, c * (1f - look.Rim * (1f - math.smoothstep(0f, 0.35f, ragged))), paint);
        }
        public const float GrainFinePx = 2.2f, GrainBrushPx = 7f, GrainAmp = 0.018f, BrushAmp = 0.014f;

        /// <summary>The foreground cloud-shadow wash at a pixel (x01, y01 of the frame, wobble 0..1 noise): a multiply.</summary>
        public static float3 Foreground(float3 c, float x01, float y01, float wobble, in PanoramaStyle look)
        {
            float y = y01 + 0.05f * (wobble - 0.5f);
            float bottom = math.smoothstep(1f - ForegroundShare, 1f, y);
            float corner = math.smoothstep(0.55f, 1f, math.abs(x01 - 0.5f) * 2f) * math.smoothstep(0.62f, 1f, y);
            return c * math.lerp(new float3(1f), look.Foreground, math.saturate(bottom + 0.7f * corner));
        }

        /// <summary>The swath edge on open snow (a screen-space pass after the shade): <paramref name="gHere"/> the groomed coverage of
        /// this pixel, <paramref name="gTowardSun"/> the most coverage within BermPx pixels toward the sun (weighted by distance),
        /// <paramref name="gSun1"/> the coverage one pixel toward the sun, <paramref name="lit"/> the cast-shadow light. Outside a swath in
        /// its lee: a cool berm shadow, and on its first pixel a crisp cool edge line (also in the face's shade at EdgeLineShade);
        /// inside at its sunward edge: a warm highlight.</summary>
        public static float3 SwathEdge(float3 c, float gHere, float gTowardSun, float gSun1, float lit, in PanoramaStyle look, float bare = 0f)
        {
            float l = math.smoothstep(0.3f, 0.7f, lit);
            float berm = math.saturate(1f - 1.4f * gHere) * gTowardSun * l;
            float line = math.saturate(1f - 2f * gHere) * math.smoothstep(0.35f, 0.75f, gSun1) * math.lerp(EdgeLineShade, 1f, l);
            c *= math.lerp(new float3(1f), BermMul, math.saturate(BermStrength * berm + EdgeLine * line));
            float hl = math.smoothstep(0.5f, 0.9f, gHere) * math.saturate(1f - 1.4f * gSun1) * l;
            return math.lerp(c, math.lerp(look.SnowLit, math.min(c * 1.18f, 255f), bare), EdgeHighlight * hl);
        }

        // ---- strokes ------------------------------------------------------------------------------------------------------------------

        /// <summary>A tree's stroke height in pixels at depth share <paramref name="depth01"/> (0 resort front .. 1 its back), from its
        /// true height and the table's screen-up per m (<paramref name="upPerM"/> = K cos phi) and the scale.</summary>
        public static float TreePx(float heightM, float upPerM, float scale, float depth01, float heightShare)
        {
            float shrink = 1f - TreeDepthShrink * math.saturate(depth01);
            float stunt = 1f - 0.35f * math.smoothstep(TreeShrinkShare, 1f, heightShare);
            return math.clamp(heightM * TreeScale * upPerM * scale * shrink * stunt, TreeMinPx * (1f - 0.25f * math.saturate(depth01)), TreeMaxPx);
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
        public static void PaintTreeShadow<TC>(ref TC img, int w, int h, float bx, float by, float tx, float ty, float widthPx, float strength, in PanoramaStyle look, float bare = 0f)
            where TC : struct, IColorBuffer
        {
            float3 mul = math.lerp(look.TreeShadow, look.Summer.TreeShadow, bare);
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
                    // a soft edge: the falloff widens to about 2 px, a painted wash, not a cut
                    float cov = math.saturate((half - dist) / math.max(1f, 0.25f * half + 0.6f) + 0.5f);
                    Multiply(ref img, w, h, x, y, mul, cov * strength * (1f - 0.5f * t));
                }
        }

        /// <summary>Foreground ground contact: a soft cool pool on the snow under a foreground tree, ellipse radii rx, ry px at
        /// (cx, cy). Bounded: it pulls each channel toward min(snow, FgPoolInk), so overlapping pools of one clump merge into one pool and
        /// never stack darker.</summary>
        public static readonly float3 FgPoolInk = new float3(146f, 162f, 210f);

        public static void PaintContactPool<TC>(ref TC img, int w, int h, float cx, float cy, float rx, float ry, float strength, float bare = 0f)
            where TC : struct, IColorBuffer
        {
            float3 ink = math.lerp(FgPoolInk, new float3(52f, 82f, 70f), bare);
            rx = math.max(rx, 1f);
            ry = math.max(ry, 1f);
            int x0 = (int)math.floor(cx - rx), x1 = (int)math.ceil(cx + rx), y0 = (int)math.floor(cy - ry), y1 = (int)math.ceil(cy + ry);
            for (int y = math.max(y0, 0); y <= math.min(y1, h - 1); y++)
                for (int x = math.max(x0, 0); x <= math.min(x1, w - 1); x++)
                {
                    float d = math.length(new float2((x + 0.5f - cx) / rx, (y + 0.5f - cy) / ry));
                    float cov = 1f - math.smoothstep(0.45f, 1f, d);
                    if (cov <= 0f)
                        continue;
                    int i = y * w + x;
                    float3 c = img.Get(i);
                    img.Set(i, math.lerp(c, math.min(c, ink), cov * strength));
                }
        }

        /// <summary>Foreground ground contact: a low snow bank over a tree's foot (base center bx, by), widthPx across: a flat
        /// half dome, lit on the sun side (sunSide -1 left, +1 right), shade-blue on the other, a soft underside into the pool.</summary>
        public static void PaintSnowBank<TC>(ref TC img, int w, int h, float bx, float by, float widthPx, float sunSide, uint seed, in PanoramaStyle look)
            where TC : struct, IColorBuffer
        {
            float rx = math.max(widthPx * 0.5f * (0.85f + 0.3f * Hash01(seed * 89u + 5u)), 1.5f), ry = rx * 0.26f;
            float cx = bx + (Hash01(seed * 97u + 3u) - 0.5f) * rx * 0.3f;
            int x0 = (int)math.floor(cx - rx), x1 = (int)math.ceil(cx + rx), y0 = (int)math.floor(by - ry), y1 = (int)math.ceil(by + ry * 0.5f);
            for (int y = math.max(y0, 0); y <= math.min(y1, h - 1); y++)
                for (int x = math.max(x0, 0); x <= math.min(x1, w - 1); x++)
                {
                    float dx = (x + 0.5f - cx) / rx, dy = (y + 0.5f - by) / (y + 0.5f < by ? ry : ry * 0.5f);
                    float d = math.length(new float2(dx, dy));
                    float cov = math.saturate((1f - d) * math.min(rx, 6f) * 0.5f + 0.5f) * (y + 0.5f < by ? 1f : 0.7f);
                    if (cov <= 0f)
                        continue;
                    float lit = math.saturate(0.5f + 0.45f * dx * sunSide - 0.35f * dy);
                    float3 c = math.lerp(look.SnowShade, look.SnowLit, lit);
                    Blend(ref img, w, h, x, y, c, cov * 0.95f);
                }
        }

        /// <summary>Canopy light 0..1 at stand scale: the light map blurred over a stand (<paramref name="blurDirect"/>, Direct) plus the
        /// edge term (<paramref name="edge"/> -1..1: cover falls toward the sun = the stand's sunward flank, rises = its far flank) and the
        /// stand's own structure (<paramref name="patch"/> 0..1, noise at about 70 m: denser dark and thinner lighter patches of age and
        /// species, which a painter shows as value changes inside one stand).</summary>
        public static float CanopyLight(float blurDirect, float edge, float patch) =>
            math.saturate(0.1f + 0.5f * blurDirect / ToneFlat + 0.7f * edge + CanopyPatch * (patch - 0.5f));
        /// <summary>Stand-scale light from the patch noise (its weight in CanopyLight).</summary>
        public const float CanopyPatch = 1.5f;

        /// <summary>Stand thinness from the patch noise (the same patch as CanopyLight): open patches of a stand let snow show between the
        /// crowns (the mass thins by SparseFloor, SparseSkip more interior trees drop): value change by structure, not by hue.</summary>
        public static float Sparse(float patch) => math.smoothstep(0.55f, 0.76f, patch);

        public const float SparseFloor = 0f, SparseSkip = 0.4f;
        /// <summary>The mass edge threshold on the cover plus its noise offsets: narrow, so the edge is crisp.</summary>
        public const float MassEdgeLo = 0.42f, MassEdgeHi = 0.47f;

        /// <summary>The forest mass color for a canopy light.</summary>
        public static float3 ForestMass(float canopy, in PanoramaStyle look) => math.lerp(look.MassShade, look.MassSun, math.saturate(canopy));

        /// <summary>The conifer stroke color for a light 0..1 over the three keys (dark, mid, lit).</summary>
        public static float3 ConiferKey(float t, in PanoramaStyle look)
        {
            t = math.saturate(t);
            return t < 0.5f ? math.lerp(look.ConiferDark, look.ConiferMid, t * 2f) : math.lerp(look.ConiferMid, look.ConiferLit, (t - 0.5f) * 2f);
        }

        /// <summary>The archetype of a tree seed: 0 spire, 1 spruce, 2 drooping fir, 3 asymmetric, 4 twin top; -1 a snag.</summary>
        public static int Archetype(uint seed)
        {
            float a = Hash01(seed * 41u + 7u);
            if (a < SnagShare)
                return -1;
            a = (a - SnagShare) / (1f - SnagShare);
            return a < 0.22f ? 0 : a < 0.62f ? 1 : a < 0.80f ? 2 : a < 0.93f ? 3 : 4;
        }

        /// <summary>The height multiplier of a tree seed: lognormal (HeightSigma), clamped to 0.6..1.6.</summary>
        public static float SizeMul(uint seed)
        {
            float u1 = math.max(Hash01(seed * 43u + 1u), 1e-4f), u2 = Hash01(seed * 47u + 2u);
            float g = math.sqrt(-2f * math.log(u1)) * math.cos(2f * math.PI * u2);
            return math.clamp(math.exp(HeightSigma * g), 0.6f, 1.6f);
        }

        /// <summary>The ragged half width of a conifer stroke at <paramref name="y01"/> (0 apex .. 1 base) on one side
        /// (<paramref name="side"/> -1 left, +1 right) for an archetype: tiers of branches (the zigzag of one brush stroke), a per-row wobble.</summary>
        public static float ConiferHalfWidth(float y01, float hp, uint seed, int arch, float side)
        {
            float width = arch == 0 ? 0.26f : arch == 2 ? 0.42f : ConiferWidth;
            float tiers = math.clamp(math.round(hp / (arch == 0 ? 4f : 5f)), 2f, 7f);
            float sawDepth = arch == 2 ? 0.55f : 0.36f;
            float saw = math.frac(y01 * tiers + Hash01(seed * 7u + 3u) * 0.3f);
            if (arch == 2)
                saw = saw * saw;   // drooping branch tips
            float prof = arch == 2 ? math.pow(y01, 0.8f) : y01;
            float body = prof * width * hp * (1f - sawDepth * 0.6f + sawDepth * saw);
            if (arch == 3)
                body *= side * (Hash01(seed * 53u) < 0.5f ? 1f : -1f) > 0f ? 1.3f : 0.75f;
            if (arch == 4 && y01 < 0.3f)
            {
                // twin top: a second leader beside the first, the gap closing down to a third of the height
                float off = 0.10f * hp * (1f - y01 / 0.3f);
                body = math.max(0f, math.abs(side * off) < 0.01f ? body : body * 0.9f + off * 0.6f);
            }
            float wob = (Hash01(seed * 31u + (uint)(y01 * 97f) + (side > 0f ? 5000u : 0u)) - 0.5f) * 0.9f;
            return math.max(0f, body + wob);
        }

        /// <summary>One conifer stroke, base center at (<paramref name="bx"/>, <paramref name="by"/>), <paramref name="hp"/> px tall.
        /// <paramref name="sunSide"/> -1 sun from the left, +1 from the right; <paramref name="canopy"/> the stand-scale light (CanopyLight);
        /// <paramref name="interior"/> 1 = inside a closed stand: only the top InteriorTop is drawn (the mass carries the rest). The lit
        /// side is a broken dab of about a quarter of the stroke, on the sunlit flank only. Snow on the lit tiers from SnowTipFrom up.</summary>
        /// <summary>A conifer at least this tall (px) carries snow as one stroke per tier; smaller ones a lighter sun side.</summary>
        public const float SnowStrokeMinPx = 14f;

        public static void PaintConifer<TC>(ref TC img, int w, int h, float bx, float by, float hp, float sunSide, float heightShare, float canopy,
            float interior, float fade, uint seed, in PanoramaStyle look, float bare = 0f) where TC : struct, IColorBuffer
        {
            int arch = Archetype(seed);
            if (arch < 0)
            {
                PaintSnag(ref img, w, h, bx, by, hp, sunSide, fade, look.Haze, seed);
                return;
            }
            float cl = math.saturate(canopy + (Hash01(seed * 11u) - 0.5f) * 0.22f);
            // a quarter of the interior strokes catch light; the sunlit flank all of them
            bool catches = cl > 0.62f || Hash01(seed * 59u) < 0.25f;
            float3 shade = ConiferKey(math.min(0.55f, cl * 0.7f), look);
            float3 lit = ConiferKey(math.saturate(cl * 0.7f + (catches ? 0.45f : 0.2f)), look);
            if (bare > 0f)
            {
                shade *= math.lerp(new float3(1f), look.Summer.Fir, bare);
                lit *= math.lerp(new float3(1f), look.Summer.Fir, bare);
            }
            float snowP = math.smoothstep(look.SnowFrom, SnowTipFull + math.max(0f, look.SnowFrom - 0.5f), heightShare) * (0.35f + 0.65f * Hash01(seed * 13u)) * (1f - bare);
            float lean = (Hash01(seed * 5u) - 0.5f) * 0.12f * hp;
            float litOff = (Hash01(seed * 61u) - 0.5f) * 0.3f;
            int yTop = (int)math.floor(by - hp), yBot = (int)math.ceil(by);
            for (int y = yTop; y <= yBot; y++)
            {
                float y01 = (y + 0.5f - (by - hp)) / hp;
                if (y01 < 0f || y01 > 1.04f)
                    continue;
                float topFade = interior > 0.5f ? 1f - math.smoothstep(InteriorTop - 0.1f, InteriorTop + 0.05f, y01) : 1f;
                if (topFade <= 0f)
                    continue;
                float hl = ConiferHalfWidth(math.min(y01, 1f), hp, seed, arch, -1f) * look.TreeWide + 0.35f;
                float hr = ConiferHalfWidth(math.min(y01, 1f), hp, seed, arch, 1f) * look.TreeWide + 0.35f;
                float cx = bx + lean * (1f - y01);
                float vcov = math.saturate((1.04f - y01) * hp) * math.saturate(y01 * hp + 0.6f) * topFade;
                // a broken dab: the lit band skips some branch rows
                bool dabRow = Hash01(seed * 67u + (uint)(y - yTop) / 2u) < 0.72f;
                int xa = (int)math.floor(cx - hl - 1f), xb = (int)math.ceil(cx + hr + 1f);
                for (int x = xa; x <= xb; x++)
                {
                    float dx = x + 0.5f - cx;
                    float half = dx < 0f ? hl : hr;
                    float cov = math.saturate(half - math.abs(dx) + 0.5f) * vcov;
                    if (cov <= 0f)
                        continue;
                    float side = dx * sunSide / math.max(half, 0.5f);   // +1 at the sun's edge
                    float litMix = dabRow ? math.smoothstep(0.38f + litOff, 0.58f + litOff, side) : 0f;
                    float3 c = math.lerp(shade, lit, litMix * (0.6f + 0.4f * (1f - y01)));
                    // snow: one short light stroke on top of each tier, sun side (trees from SnowStrokeMinPx); a small tree only
                    // takes a lighter sun side (single-pixel dots read as dandruff), so does a stand's inside where every tree carries snow
                    if (snowP > 0f && y01 < 0.85f && side > 0.05f)
                    {
                        if (hp >= SnowStrokeMinPx && (interior <= 0.5f || look.SnowFrom >= 0f))
                        {
                            float tiers = math.clamp(math.round(hp / 6f), 3f, 7f), ft = y01 * tiers - math.floor(y01 * tiers);
                            uint tier = (uint)math.floor(y01 * tiers);
                            if (ft * hp / tiers < 1.3f && Hash01(seed * 31u + tier * 17u) < snowP * 1.4f)
                                c = math.lerp(c, BranchSnow, math.smoothstep(0.05f, 0.4f, side));
                        }
                        else
                            c = math.lerp(c, BranchSnow, look.SnowSide * snowP * side);
                    }
                    c = math.lerp(c, look.Haze, fade);
                    Blend(ref img, w, h, x, y, c, cov * look.TreeAlpha);
                }
            }
        }

        /// <summary>A bare dead snag: a thin gray trunk with a few broken branch stubs.</summary>
        public static void PaintSnag<TC>(ref TC img, int w, int h, float bx, float by, float hp, float sunSide, float fade, float3 fadeTo, uint seed)
            where TC : struct, IColorBuffer
        {
            float3 c = math.lerp(new float3(92f, 84f, 82f), fadeTo, fade);
            PaintLine(ref img, w, h, new float2(bx, by), new float2(bx + (Hash01(seed) - 0.5f) * 1.5f, by - hp * 0.9f), c, 1.1f, 0.9f);
            for (int i = 0; i < 3; i++)
            {
                float y = by - hp * (0.35f + 0.18f * i);
                float l = hp * 0.12f * (1f - 0.25f * i);
                float sd = Hash01(seed * 3u + (uint)i) < 0.5f ? -1f : 1f;
                PaintLine(ref img, w, h, new float2(bx, y), new float2(bx + sd * l, y - l * 0.4f), c, 0.8f, 0.75f);
            }
        }

        /// <summary>Lone trees on open snow: a broadleaf whose stand cover is under LoneStand keeps LoneKeep of its kind at LoneScale
        /// size (a field of single icons reads as dandelions); a dead tree is painted only inside a stand of at least SnagFromStand.</summary>
        public const float LoneStand = 0.3f, LoneKeep = 0.33f, LoneScale = 0.5f, SnagFromStand = 0.6f;

        /// <summary>One bare broadleaf as a painter draws it on a stand wash: a trunk and a fan of three branch strokes, no crown disc.</summary>
        public static void PaintFan<TC>(ref TC img, int w, int h, float bx, float by, float hp, float fade, float3 fadeTo, uint seed)
            where TC : struct, IColorBuffer
        {
            float3 ink = math.lerp(FanInk * (0.92f + 0.16f * Hash01(seed * 3u)), fadeTo, fade);
            float2 b0 = new float2(bx, by), top = new float2(bx + (Hash01(seed * 5u) - 0.5f) * hp * 0.12f, by - hp * 0.9f);
            PaintLine(ref img, w, h, b0, top, ink, math.max(0.9f, hp * 0.07f), 0.85f);
            for (int i = 0; i < 3; i++)
            {
                float ang = math.radians((i - 1) * 32f + (Hash01(seed * 11u + (uint)i) - 0.5f) * 14f);
                float2 s0 = math.lerp(b0, top, 0.45f + 0.12f * i);
                float len = hp * (0.38f + 0.14f * Hash01(seed * 17u + (uint)i));
                PaintLine(ref img, w, h, s0, s0 + new float2(math.sin(ang), -math.cos(ang)) * len, ink, 0.85f, 0.6f);
            }
        }

        /// <summary>A bare broadleaf drawn large (a foreground frame tree where the game's nearby trees are broadleaves): a trunk
        /// and BareLevels of forking limbs, each fork 0.72 x shorter and 0.62 x thinner, the outer twigs fainter (the twig haze). No
        /// recursion: each leaf path is walked from the trunk and a segment is drawn by the first path through it.</summary>
        public const int BareLevels = 5;
        public static readonly float3 BareInk = new float3(64f, 56f, 60f);

        public static void PaintBareTree<TC>(ref TC img, int w, int h, float bx, float by, float hp, uint seed) where TC : struct, IColorBuffer
        {
            float trunkW = math.max(1.2f, hp * 0.045f);
            float2 b0 = new float2(bx, by), t0 = b0 + new float2((Hash01(seed * 5u) - 0.5f) * hp * 0.06f, -hp * 0.36f);
            PaintLine(ref img, w, h, b0, t0, BareInk, trunkW, 0.95f);
            int n = 1 << BareLevels;
            for (int leaf = 0; leaf < n; leaf++)
            {
                float2 p = t0;
                float ang = (Hash01(seed * 7u) - 0.5f) * 0.2f, len = hp * 0.27f, wd = trunkW * 0.72f;
                uint code = 1u;
                for (int l = 0; l < BareLevels; l++)
                {
                    int bit = (leaf >> (BareLevels - 1 - l)) & 1;
                    code = code * 2u + (uint)bit;
                    float spread = math.radians(16f + 16f * Hash01(seed * 131u + code * 7u));
                    ang = math.clamp(ang + (bit == 0 ? -spread : spread) + (Hash01(seed * 17u + code * 13u) - 0.5f) * 0.3f, -1.3f, 1.3f);
                    float2 q = p + new float2(math.sin(ang), -math.cos(ang)) * len * (0.8f + 0.4f * Hash01(seed * 19u + code * 3u));
                    if ((leaf & ((1 << (BareLevels - 1 - l)) - 1)) == 0)
                        PaintLine(ref img, w, h, p, q, BareInk, math.max(0.6f, wd), l < 3 ? 0.9f : 0.5f);
                    p = q;
                    len *= 0.72f;
                    wd *= 0.62f;
                }
            }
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

        // ---- inked polylines (one stroke per line, no beads) ---------------------------------------------------------------------

        /// <summary>floats per point of an inked screen line: x, y (px), k (below 0 hidden: the segments on either side are not
        /// drawn; else 0..1 mixes the pass's alpha a0 -> a1), width (px).</summary>
        public const int InkStride = 4;

        /// <summary>An empty touched box (x0, y0, x1, y1) for InkCover.</summary>
        public static int4 InkBoxEmpty => new int4(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);

        /// <summary>the stroke coverage of one screen line into <paramref name="mask"/> (one float per
        /// pixel, 0 where nothing is drawn): pixel coverage x alpha, the max over every segment. Joints and self-overlaps never blend twice,
        /// so a line under alpha 1 has no beads (a PaintLine per segment darkens every joint). The line is the points
        /// line[at + InkStride * i], i in 0 .. n (InkStride). <paramref name="addPx"/> widens every point (a casing). Dashes: with
        /// <paramref name="dashPeriod"/> above 0, <paramref name="dashOn"/> px of every period of screen arc are drawn. Several lines may
        /// share the mask (one color): their overlaps take the max too. <paramref name="box"/> grows to the touched pixels.</summary>
        public static void InkCover<TL, TM>(ref TM mask, int w, int h, ref TL line, int at, int n, float a0, float a1, float addPx,
            float dashOn, float dashPeriod, ref int4 box)
            where TL : struct, TrailMapRules.IFloatGrid
            where TM : struct, TrailMapRules.IFloatGrid =>
            InkCoverScaled(ref mask, w, h, ref line, at, n, a0, a1, 1f, addPx, dashOn, dashPeriod, ref box);

        /// <summary>InkCover with every point's width times <paramref name="mulW"/> before <paramref name="addPx"/> (a road ribbon's
        /// narrower small road and its center line).</summary>
        public static void InkCoverScaled<TL, TM>(ref TM mask, int w, int h, ref TL line, int at, int n, float a0, float a1, float mulW, float addPx,
            float dashOn, float dashPeriod, ref int4 box)
            where TL : struct, TrailMapRules.IFloatGrid
            where TM : struct, TrailMapRules.IFloatGrid
        {
            float run = 0f;
            for (int i = 0; i + 1 < n; i++)
            {
                int o = at + i * InkStride;
                float2 a = new float2(line.Get(o), line.Get(o + 1)), b = new float2(line.Get(o + InkStride), line.Get(o + InkStride + 1));
                float ka = line.Get(o + 2), kb = line.Get(o + InkStride + 2);
                float len = math.distance(a, b);
                if (ka >= 0f && kb >= 0f)
                    InkSegment(ref mask, w, h, a, b, len, math.lerp(a0, a1, ka), math.lerp(a0, a1, kb),
                        line.Get(o + 3) * mulW + addPx, line.Get(o + InkStride + 3) * mulW + addPx, run, dashOn, dashPeriod, ref box);
                run += len;
            }
        }

        private static void InkSegment<TM>(ref TM mask, int w, int h, float2 a, float2 b, float len, float aa, float ab, float wa, float wb,
            float run, float dashOn, float dashPeriod, ref int4 box)
            where TM : struct, TrailMapRules.IFloatGrid
        {
            if (aa <= 0f && ab <= 0f)
                return;
            float r = 0.5f * math.max(wa, wb) + 1f;
            int x0 = math.max(0, (int)math.floor(math.min(a.x, b.x) - r)), x1 = math.min(w - 1, (int)math.ceil(math.max(a.x, b.x) + r));
            int y0 = math.max(0, (int)math.floor(math.min(a.y, b.y) - r)), y1 = math.min(h - 1, (int)math.ceil(math.max(a.y, b.y) + r));
            if (x0 > x1 || y0 > y1)
                return;
            float2 ab2 = b - a;
            float len2 = math.max(math.lengthsq(ab2), 1e-4f);
            bool touched = false;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float2 p = new float2(x + 0.5f, y + 0.5f);
                    float t = math.saturate(math.dot(p - a, ab2) / len2);
                    float cov = math.saturate(math.lerp(wa, wb, t) * 0.5f - math.length(p - (a + ab2 * t)) + 0.5f) * math.lerp(aa, ab, t);
                    if (dashPeriod > 0f && cov > 0f)
                    {
                        float s = run + t * len;
                        float ph = s - math.floor(s / dashPeriod) * dashPeriod;
                        float inside = ph < dashOn ? math.min(ph, dashOn - ph) : -math.min(ph - dashOn, dashPeriod - ph);
                        cov *= math.saturate(inside + 0.5f);
                    }
                    if (cov <= 0f)
                        continue;
                    int i = y * w + x;
                    if (cov > mask.Get(i))
                        mask.Set(i, cov);
                    touched = true;
                }
            if (touched)
                box = new int4(math.min(box.x, x0), math.min(box.y, y0), math.max(box.z, x1), math.max(box.w, y1));
        }

        /// <summary>blends <paramref name="c"/> once at the mask's coverage over every pixel of
        /// <paramref name="box"/> and zeroes the mask there again (the mask is all zero between strokes).</summary>
        public static void InkBlend<TC, TM>(ref TC img, ref TM mask, int w, int h, int4 box, float3 c)
            where TC : struct, IColorBuffer
            where TM : struct, TrailMapRules.IFloatGrid
        {
            for (int y = math.max(box.y, 0); y <= math.min(box.w, h - 1); y++)
                for (int x = math.max(box.x, 0); x <= math.min(box.z, w - 1); x++)
                {
                    int i = y * w + x;
                    float m = mask.Get(i);
                    if (m <= 0f)
                        continue;
                    img.Set(i, math.lerp(img.Get(i), c, math.saturate(m)));
                    mask.Set(i, 0f);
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
            float wallM, float angDeg, float3 sun, float fog, uint seed, float bare = 0f) where TC : struct, IColorBuffer where TT : struct, TrailMapRules.IFloatGrid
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
            float3 wallLit = WallStain(seed), wallShade = WallShadeOf(wallLit);
            // four walls: outward normals -az (c0c1), +ax (c1c2), +az (c2c3), -ax (c3c0); draw the ones facing the viewer
            for (int k = 0; k < 4; k++)
            {
                float2 nrm = k == 0 ? -az : k == 1 ? ax : k == 2 ? az : -ax;
                float2 nn = math.normalizesafe(nrm);
                if (math.dot(nn, toViewer) <= 0f)
                    continue;
                float litK = math.saturate(math.dot(nn, sunXZ) * 0.9f + 0.35f);
                float3 col = math.lerp(math.lerp(wallShade, wallLit, litK), haze, fog);
                float2 ga = k == 0 ? g0 : k == 1 ? g1 : k == 2 ? g2 : g3, gb = k == 0 ? g1 : k == 1 ? g2 : k == 2 ? g3 : g0;
                float2 ta = k == 0 ? t0 : k == 1 ? t1 : k == 2 ? t2 : t3, tb = k == 0 ? t1 : k == 1 ? t2 : k == 2 ? t3 : t0;
                FillQuad(ref img, v.Width, v.Height, ga, gb, tb, ta, col, 1f);
                // gable ends (the walls across the ridge, k = 1 and 3) get the roof triangle as wall
                if (k == 1 || k == 3)
                {
                    float2 apex = k == 1 ? q1 : q0;
                    FillQuad(ref img, v.Width, v.Height, ta, tb, apex, apex, col, 1f);
                }
                // windows: rows of dark 1 x 2 px ticks (glass by day), one in WindowWarmShare warm; a second row on tall walls
                float len = math.length(gb - ga), tall = math.length(math.lerp(ta, tb, 0.5f) - math.lerp(ga, gb, 0.5f));
                int nWin = (int)math.floor(len / WindowSpacingPx), nRow = tall >= 11f ? 2 : tall >= 4f ? 1 : 0;
                for (int row = 0; row < nRow; row++)
                    for (int i = 1; i <= nWin; i++)
                    {
                        float t = i / (nWin + 1f);
                        float2 wp = math.lerp(math.lerp(ga, gb, t), math.lerp(ta, tb, t), nRow == 2 ? (row == 0 ? 0.3f : 0.68f) : 0.45f);
                        uint wh = seed * 19u + (uint)(k * 97 + row * 31 + i);
                        if (Hash01(wh * 7u + 1u) < 0.12f)
                            continue;   // a blank bay now and then: a wall, not a grid
                        float3 wc = math.lerp(Hash01(wh) < WindowWarmShare ? WindowLight : WindowGlass, haze, fog);
                        Blend(ref img, v.Width, v.Height, (int)math.floor(wp.x), (int)math.floor(wp.y), wc, 0.95f);
                        Blend(ref img, v.Width, v.Height, (int)math.floor(wp.x), (int)math.floor(wp.y) - 1, wc, 0.85f);
                    }
            }
            // roof planes: the -az side (c0c1 eave) and the +az side (c3c2 eave), the far one first
            float2 nA = math.normalizesafe(-az), nB = math.normalizesafe(az);
            bool aFirst = math.dot(nA, toViewer) < math.dot(nB, toViewer);
            for (int pass = 0; pass < 2; pass++)
            {
                bool sideA = (pass == 0) == aFirst;
                float2 nn = sideA ? nA : nB;
                float rise = roofM - wallM, run = dM * 0.5f;
                float3 n3 = math.normalize(new float3(nn.x * rise, run, nn.y * rise));
                float litK = math.saturate(0.2f + 1.1f * math.dot(n3, sun));
                float3 col = math.lerp(math.lerp(math.lerp(RoofShade, RoofLit, litK), PanoramaSummer.Roof(seed, litK), bare), haze, fog);
                if (sideA)
                    FillQuad(ref img, v.Width, v.Height, t0, t1, q1, q0, col, 1f);
                else
                    FillQuad(ref img, v.Width, v.Height, t3, t2, q1, q0, col, 1f);
            }
            // the eave line on the viewer's side: a thin dark edge that separates the snow roof from the snow behind
            float2 e0 = math.dot(nA, toViewer) > 0f ? t0 : t3, e1 = math.dot(nA, toViewer) > 0f ? t1 : t2;
            PaintLine(ref img, v.Width, v.Height, e0, e1, math.lerp(Eave, haze, fog), 1f, 0.9f);
            // a chimney on a lodge-size building: a short dark stack on the ridge a third from one end
            if (wM * dM >= 300f && Hash01(seed * 23u + 9u) < 0.75f)
            {
                float2 cp = math.lerp(r0, r1, Hash01(seed * 29u) < 0.5f ? 0.3f : 0.7f);
                float2 cb = ProjXY(ref fTab, ref cTab, v, cp, g + roofM - 0.5f), ctop = ProjXY(ref fTab, ref cTab, v, cp, g + roofM + 4f);
                PaintLine(ref img, v.Width, v.Height, cb, ctop, math.lerp(wallShade * 0.8f, haze, fog), math.max(2.2f, math.length(ctop - cb) * 0.6f), 0.95f);
                PaintLine(ref img, v.Width, v.Height, ctop - new float2(0.9f, 0f), ctop + new float2(0.9f, 0f), math.lerp(RoofLit, haze, fog), 1f, 0.8f);
            }
        }

        private static void Corners(float x, float z, float wM, float dM, float angDeg, float grow, out float2 c0, out float2 c1, out float2 c2, out float2 c3)
        {
            float a = math.radians(angDeg);
            float2 ax = new float2(math.cos(a), -math.sin(a)) * (wM * 0.5f * grow), az = new float2(math.sin(a), math.cos(a)) * (dM * 0.5f * grow);
            c0 = new float2(x, z) - ax - az;
            c1 = new float2(x, z) + ax - az;
            c2 = new float2(x, z) + ax + az;
            c3 = new float2(x, z) - ax + az;
        }

        /// <summary>The base pad under a building: packed snow in two soft rings (PadGrow and its midpoint), on the ground plane at
        /// <paramref name="g"/>.</summary>
        public static void PaintBuildingPad<TC, TT>(ref TC img, ref TT fTab, ref TT cTab, in View v, float x, float z, float g, float wM, float dM,
            float angDeg, float fog, float bare = 0f) where TC : struct, IColorBuffer where TT : struct, TrailMapRules.IFloatGrid
        {
            float3 col = math.lerp(math.lerp(PadSnow, PadBare, bare), Haze, fog);
            for (int ring = 0; ring < 2; ring++)
            {
                Corners(x, z, wM, dM, angDeg, ring == 0 ? PadGrow : 0.5f * (1f + PadGrow), out float2 c0, out float2 c1, out float2 c2, out float2 c3);
                FillQuad(ref img, v.Width, v.Height, ProjXY(ref fTab, ref cTab, v, c0, g), ProjXY(ref fTab, ref cTab, v, c1, g),
                    ProjXY(ref fTab, ref cTab, v, c2, g), ProjXY(ref fTab, ref cTab, v, c3, g), col, PadAlpha * (1f - fog));
            }
        }

        /// <summary>A building's cast shadow: the footprint swept along the sun's ground direction by its mean height over the tangent
        /// of the sun altitude (the union of the footprint, the shifted footprint and the four swept edges), multiplied once.</summary>
        public static void PaintBuildingShadow<TC, TT>(ref TC img, ref TT fTab, ref TT cTab, in View v, float x, float z, float g, float wM, float dM,
            float heightM, float angDeg, float3 sun, float fog) where TC : struct, IColorBuffer where TT : struct, TrailMapRules.IFloatGrid
        {
            Corners(x, z, wM, dM, angDeg, 1f, out float2 c0, out float2 c1, out float2 c2, out float2 c3);
            float2 shift = -math.normalizesafe(new float2(sun.x, sun.z)) * heightM / math.tan(math.radians(SunAltDeg));
            // no managed arrays (Burst-safe): the 8 projected points as locals
            float2 a0 = ProjXY(ref fTab, ref cTab, v, c0, g), a1 = ProjXY(ref fTab, ref cTab, v, c1, g), a2 = ProjXY(ref fTab, ref cTab, v, c2, g), a3 = ProjXY(ref fTab, ref cTab, v, c3, g);
            float2 b0 = ProjXY(ref fTab, ref cTab, v, c0 + shift, g), b1 = ProjXY(ref fTab, ref cTab, v, c1 + shift, g),
                b2 = ProjXY(ref fTab, ref cTab, v, c2 + shift, g), b3 = ProjXY(ref fTab, ref cTab, v, c3 + shift, g);
            float2 lo = math.min(math.min(math.min(a0, a1), math.min(a2, a3)), math.min(math.min(b0, b1), math.min(b2, b3)));
            float2 hi = math.max(math.max(math.max(a0, a1), math.max(a2, a3)), math.max(math.max(b0, b1), math.max(b2, b3)));
            for (int y = (int)math.floor(lo.y); y <= (int)math.ceil(hi.y); y++)
                for (int xx = (int)math.floor(lo.x); xx <= (int)math.ceil(hi.x); xx++)
                {
                    int hits = 0;
                    for (int s = 0; s < 4; s++)
                    {
                        float2 q = new float2(xx + 0.25f + 0.5f * (s & 1), y + 0.25f + 0.5f * (s >> 1));
                        if (InConvex(q, a0, a1, a2, a3) || InConvex(q, b0, b1, b2, b3) || InConvex(q, a0, a1, b1, b0) || InConvex(q, a1, a2, b2, b1)
                            || InConvex(q, a2, a3, b3, b2) || InConvex(q, a3, a0, b0, b3))
                            hits++;
                    }
                    if (hits > 0)
                        Multiply(ref img, v.Width, v.Height, xx, y, BuildingShadowMul, 0.9f * hits * 0.25f * (1f - fog));
                }
        }

        // ---- view choice --------------------------------------------------------------------------------------------------------------

        /// <summary>The azimuth score: the visible trail length (every trail weighted by sqrt of its length, so a long one cannot win alone;
        /// passed in as <paramref name="weightedVisible"/>) times a bonus for looking uphill (the base at the bottom, as resort maps do)
        /// minus a penalty per hidden lift end.</summary>
        public static float AzimuthScore(float weightedVisible, float uphillCos, int hiddenLiftEnds) =>
            weightedVisible * (0.8f + 0.2f * uphillCos) * math.pow(0.85f, hiddenLiftEnds);

        /// <summary>the trees are read over the main grid only (the game: the box plus PanoramaSystem.MarginM), so a
        /// view that sees past it showed the forest stopping on a straight line, a vertical wall in the picture. Trees thin out over the last
        /// TreeEdgeFadeM before the main grid's edge instead.</summary>
        public const float TreeEdgeFadeM = 250f;

        /// <summary>The share of trees kept at <paramref name="p"/> near the main grid's edge (1 farther in than TreeEdgeFadeM).</summary>
        public static float TreeEdgeKeep(float2 p, float minX, float minZ, float maxX, float maxZ)
        {
            float d = math.min(math.min(p.x - minX, maxX - p.x), math.min(p.y - minZ, maxZ - p.y));
            return math.smoothstep(0f, TreeEdgeFadeM, d);
        }

        /// <summary>Is tree <paramref name="i"/> (input order) kept by the edge fade (a stable hash, its own salt)?</summary>
        public static bool TreeEdgeKept(int i, float keep) => keep >= 1f || Hash01((uint)i * 2246822519u + 29u) < keep;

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
