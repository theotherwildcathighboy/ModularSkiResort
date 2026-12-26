// PanoramaStyle.cs - the art styles of the painted map. A style is one record of colors, numbers and small switches; there is one painter, and
// its passes read the record from PanoramaState. A new style is a new row in Of. The trail inks, the lift red, the names and their halos are not
// in it: a map must read the same in every style. Classic's colors are PanoramaRules' palette. Burst-safe, shared with the host.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public struct PanoramaStyle
    {
        /// <summary>The saved numbers (SkiSetting.MapStyle): never renumber one. An unknown number is Classic.</summary>
        public const int Classic = 0, Alpine = 1, Watercolor = 2, Count = 3;
        /// <summary>How rock is drawn (PanoramaRocks): bands along the contour, buttresses down the fall line, a dry brush.</summary>
        public const int RockBands = 0, RockButtress = 1, RockBrush = 2;

        // ---- snow and light ----
        public float3 SnowLit, SnowBright, SnowToned, SnowMid, SnowShade, SnowShadow, SnowReflect, GroomWhite, IceEdge, IceCore;
        /// <summary>What a cast shadow, a tree's shadow and the wash over the foreground multiply the snow with.</summary>
        public float3 Cast, CastBounce, TreeShadow, Foreground;
        /// <summary>Contrast 0 = the light as it is, 1 = twice as far from flat snow. Two washes meet between WashLo and WashHi of a step. Micro =
        /// the brush marks in the snow.</summary>
        public float Contrast, WashLo, WashHi, Micro;

        // ---- rock ----
        public int Rock;
        public float3 RockShade, RockMid, RockSun, RockDark;

        // ---- trees ----
        public float3 MassShade, MassSun, ConiferDark, ConiferMid, ConiferLit;
        /// <summary>FillerPerHa and Skip: how closed a stand is painted. TreeWide and TreeAlpha: a stroke's width and how much it covers. Trees
        /// carry snow from SnowFrom of the mountain's height, small ones as a lighter sun side (SnowSide). StandSoft widens a stand's edge.</summary>
        public float FillerPerHa, Skip, TreeWide, TreeAlpha, SnowFrom, SnowSide, StandSoft;

        // ---- sky and distance ----
        public float3 SkyZenith, SkyHorizon, SkyWarm, CloudLit, CloudShade, BackNear, BackFar, BackSun, BackForest, BackHaze, Haze;
        /// <summary>Clouds: how dense. SkyWash: how unevenly the sky is washed in.</summary>
        public float Clouds, SkyWash;

        // ---- medium and paper ----
        /// <summary>Wet paint: Rim = the dark line of pigment where a wash dried, Grain = pigment in the paper's hollows, Pool = washes that dried
        /// lighter and darker, Margin = the bare paper around the picture (a share of its width). All 0 = none.</summary>
        public float Rim, Grain, Pool, Margin;
        /// <summary>The paper of the poster's band, plates and small frames, its rules, its bars and its quiet type.</summary>
        public float3 Paper, Rule, Track, Dim;

        /// <summary>The ground, the leaves and the hills where no snow lies (PanoramaSummer).</summary>
        public SummerLook Summer;

        public static PanoramaStyle Of(int id)
        {
            var s = new PanoramaStyle
            {
                Summer = SummerLook.Of(id),
                SnowLit = PanoramaRules.SnowLit, SnowBright = PanoramaRules.SnowBright, SnowToned = PanoramaRules.SnowToned, SnowMid = PanoramaRules.SnowMid,
                SnowShade = PanoramaRules.SnowShade, SnowShadow = PanoramaRules.SnowShadow, SnowReflect = PanoramaRules.SnowReflect, GroomWhite = PanoramaRules.GroomWhite,
                IceEdge = PanoramaRules.IceEdge, IceCore = PanoramaRules.IceCore,
                Cast = PanoramaRules.CastMul, CastBounce = PanoramaRules.CastMulBounce, TreeShadow = PanoramaRules.TreeShadowMul, Foreground = PanoramaRules.ForegroundMul,
                WashLo = 0.3f, WashHi = 0.7f, Micro = PanoramaRules.MicroAmp,
                Rock = RockBands, RockShade = new float3(82f, 86f, 130f), RockMid = new float3(130f, 120f, 134f), RockSun = new float3(190f, 174f, 166f), RockDark = new float3(60f, 62f, 104f),
                MassShade = PanoramaRules.MassShade, MassSun = PanoramaRules.MassSun,
                ConiferDark = PanoramaRules.ConiferDark, ConiferMid = PanoramaRules.ConiferMid, ConiferLit = PanoramaRules.ConiferLit,
                FillerPerHa = PanoramaRules.FillerPerHa, Skip = PanoramaRules.InteriorSkip, TreeWide = 1f, TreeAlpha = 0.97f, SnowFrom = PanoramaRules.SnowTipFrom, SnowSide = 0.3f,
                SkyZenith = PanoramaRules.SkyZenith, SkyHorizon = PanoramaRules.SkyHorizon, SkyWarm = PanoramaRules.SkyWarm, CloudLit = PanoramaRules.CloudLit, CloudShade = PanoramaRules.CloudShade,
                BackNear = PanoramaRules.BackNear, BackFar = PanoramaRules.BackFar, BackSun = PanoramaRules.BackSun, BackForest = PanoramaRules.BackForest, BackHaze = PanoramaRules.BackHaze,
                Haze = PanoramaRules.Haze, Clouds = 0.9f,
                Paper = PosterRules.PanoPaper, Rule = PosterRules.BandRule, Track = PosterRules.BandTrack, Dim = PosterRules.BandDim,
            };
            if (id == Alpine)
            {
                // high mountain light: warm snow against cobalt shadows under a deep sky, timber dark and thick with snow on it
                s.SnowLit = new float3(255f, 251f, 239f);
                s.SnowBright = new float3(241f, 241f, 242f);
                s.SnowToned = new float3(218f, 228f, 246f);
                s.SnowMid = new float3(180f, 199f, 236f);
                s.SnowShade = new float3(140f, 166f, 220f);
                s.SnowShadow = new float3(66f, 98f, 178f);
                s.SnowReflect = new float3(126f, 148f, 212f);
                s.IceEdge = new float3(200f, 221f, 244f);
                s.IceCore = new float3(134f, 181f, 226f);
                s.Cast = new float3(0.40f, 0.52f, 0.82f);
                s.CastBounce = new float3(0.55f, 0.66f, 0.92f);
                s.TreeShadow = new float3(0.50f, 0.62f, 0.86f);
                s.Contrast = 0.14f;
                s.WashLo = 0.34f;
                s.WashHi = 0.66f;
                s.Rock = RockButtress;
                s.RockShade = new float3(58f, 68f, 116f);
                s.RockMid = new float3(118f, 104f, 116f);
                s.RockSun = new float3(214f, 184f, 156f);
                s.RockDark = new float3(38f, 44f, 84f);
                s.MassShade = new float3(8f, 24f, 36f);
                s.MassSun = new float3(66f, 108f, 84f);
                s.ConiferDark = new float3(8f, 22f, 34f);
                s.ConiferMid = new float3(24f, 50f, 50f);
                s.ConiferLit = new float3(78f, 114f, 88f);
                s.FillerPerHa = 125f;
                s.Skip = 0.16f;
                s.TreeWide = 0.88f;
                s.SnowFrom = -0.6f;
                s.SnowSide = 0.75f;
                s.SkyZenith = new float3(28f, 78f, 158f);
                s.SkyHorizon = new float3(168f, 204f, 236f);
                s.SkyWarm = new float3(226f, 230f, 232f);
                s.Clouds = 0.35f;
                s.BackNear = new float3(98f, 124f, 184f);
                s.BackFar = new float3(140f, 168f, 214f);
                s.BackSun = new float3(214f, 216f, 232f);
                s.BackForest = new float3(44f, 68f, 98f);
                s.BackHaze = new float3(150f, 176f, 218f);
                s.Haze = new float3(176f, 201f, 233f);
                s.Paper = new float3(238f, 242f, 247f);
                s.Rule = new float3(168f, 182f, 202f);
                s.Track = new float3(208f, 217f, 230f);
                s.Dim = new float3(84f, 96f, 118f);
            }
            else if (id == Watercolor)
            {
                // thin washes on white paper: no black, no hard light, the stands one wet mass with a few strokes in it
                s.SnowLit = new float3(255f, 253f, 247f);
                s.SnowBright = new float3(243f, 243f, 244f);
                s.SnowToned = new float3(223f, 230f, 245f);
                s.SnowMid = new float3(210f, 221f, 241f);
                s.SnowShade = new float3(182f, 199f, 230f);
                s.SnowShadow = new float3(126f, 146f, 200f);
                s.SnowReflect = new float3(182f, 180f, 220f);
                s.IceEdge = new float3(204f, 224f, 236f);
                s.IceCore = new float3(142f, 188f, 216f);
                s.Cast = new float3(0.68f, 0.74f, 0.87f);
                s.CastBounce = new float3(0.79f, 0.82f, 0.92f);
                s.TreeShadow = new float3(0.74f, 0.79f, 0.90f);
                s.Foreground = new float3(0.94f, 0.95f, 0.98f);
                s.WashLo = 0.2f;
                s.WashHi = 0.8f;
                s.Micro = 0.02f;
                s.Rock = RockBrush;
                s.RockShade = new float3(112f, 106f, 138f);
                s.RockMid = new float3(162f, 140f, 138f);
                s.RockSun = new float3(210f, 182f, 156f);
                s.RockDark = new float3(104f, 100f, 126f);
                s.MassShade = new float3(86f, 112f, 112f);
                s.MassSun = new float3(154f, 172f, 138f);
                s.ConiferDark = new float3(62f, 90f, 94f);
                s.ConiferMid = new float3(96f, 122f, 108f);
                s.ConiferLit = new float3(140f, 158f, 120f);
                s.FillerPerHa = 90f;
                s.Skip = 0.36f;
                s.TreeWide = 1.15f;
                s.TreeAlpha = 0.62f;
                s.SnowFrom = 0.8f;
                s.SnowSide = 0f;
                s.StandSoft = 0.05f;
                s.SkyZenith = new float3(112f, 164f, 208f);
                s.SkyHorizon = new float3(236f, 236f, 232f);
                s.SkyWarm = new float3(250f, 238f, 222f);
                s.CloudLit = new float3(253f, 252f, 249f);
                s.CloudShade = new float3(214f, 219f, 230f);
                s.SkyWash = 0.7f;
                s.BackNear = new float3(152f, 168f, 206f);
                s.BackFar = new float3(200f, 208f, 224f);
                s.BackSun = new float3(226f, 228f, 236f);
                s.BackForest = new float3(124f, 144f, 152f);
                s.BackHaze = new float3(212f, 218f, 228f);
                s.Haze = new float3(222f, 228f, 234f);
                s.Rim = 0.15f;
                s.Grain = 2.2f;
                s.Pool = 0.16f;
                s.Margin = 0.012f;
                s.Paper = new float3(251f, 249f, 243f);
                s.Rule = new float3(206f, 200f, 188f);
                s.Track = new float3(233f, 228f, 217f);
            }
            return s;
        }
    }
}
