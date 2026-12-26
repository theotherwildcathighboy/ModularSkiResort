// PrintRules.cs - the look of a printed trail map: line widths, inks, type sizes, and what a place for a name costs. Pure numbers and helpers
// (no Unity engine call), shared by the lettering (PrintWork), the poster's layouts (PrintSheet) and the host.
// The conventions of printed maps: a lift is a thick red line that opens for its name, a trail opens for its name and difficulty mark, a base
// area is a red marker with its height, a number stands only where a name finds no room.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Sizes in px of one painting.</summary>
    public struct PrintStyle
    {
        public float TrailPx, LiftPx, BasePx, SpotPx, HaloPx, TrailW, LiftW, CasingW, DotR, MarkPx, GapPx, DiscR;
        /// <summary>A lift's line: its ink and how much its light edge covers.</summary>
        public float3 LiftInk;
        public float LiftEdge;
    }

    public static class PrintRules
    {
        /// <summary>The lifts' ink, the marker of a base area (a little lighter, white type stands on it) and the paper around ink.</summary>
        public static readonly float3 LiftInk = new float3(150f, 20f, 32f), BaseFill = new float3(196f, 36f, 40f), Halo = new float3(255f, 255f, 255f), Steel = new float3(52f, 58f, 72f);

        /// <summary>The trail inks: strong enough for type on snow. Black type is not quite black, as print is.</summary>
        public static readonly float3 Green = new float3(0f, 132f, 62f), Blue = new float3(0f, 92f, 190f), Black = new float3(22f, 22f, 26f),
            Red = new float3(222f, 44f, 34f), Route = new float3(214f, 104f, 0f);

        public static float3 Ink(int ink) => ink == PanoramaPasses.InkGreen ? Green : ink == PanoramaPasses.InkBlue ? Blue : ink == PanoramaPasses.InkRed ? Red
            : ink == PanoramaPasses.InkRoute ? Route : Black;

        /// <summary>Type is set this much narrower than the face draws it: names along lines are long and lines are short.</summary>
        public const float Squeeze = 0.86f;

        /// <summary>The type size of a trail name as a share of the painting's height; the hub's small picture needs larger type.</summary>
        public const float PosterShare = 0.0172f, HubShare = 0.0265f, MinPx = 13f;

        public static PrintStyle StyleOf(int paintH, float share)
        {
            float px = math.max(MinPx, paintH * share), k = px / 36f;
            return new PrintStyle
            {
                TrailPx = px, LiftPx = px * 1.08f, BasePx = px * 1.02f, SpotPx = px * 1.02f, HaloPx = math.max(1.6f, 4.6f * k),
                TrailW = math.max(1.7f, 4.6f * k), LiftW = math.max(2.6f, 7.6f * k), CasingW = math.max(0.8f, 1.9f * k),
                DotR = math.max(2.6f, 8f * k), MarkPx = px * 0.78f, GapPx = px * 0.30f, DiscR = px * 0.62f,
                LiftInk = LiftInk, LiftEdge = 0.85f,
            };
        }

        /// <summary>The Overview's mountain: its content ends at this share of the height, the hub's words stand below.</summary>
        public const float MountainBottom = 0.76f, MountainSky = 0.20f;

        /// <summary>A trail without snow: nobody skis it, so its line is thinner, its light edge weaker, its ink mixed with the meadow's.</summary>
        public const float DryW = 0.62f, DryEdge = 0.35f, DryPale = 0.38f;
        public static readonly float3 DryTo = new float3(206f, 212f, 168f);

        /// <summary>Its lines: small, without names. The trails are a touch stronger than on the map. A lift is a thin steel rope: the hub's
        /// chairs show it, and red is left for a lift with a fault.</summary>
        public static PrintStyle MountainStyle(int paintH)
        {
            float k = paintH / 480f;
            PrintStyle s = StyleOf(paintH, HubShare);
            s.TrailW = 2.6f * k;
            s.LiftW = 1.5f * k;
            s.CasingW = 0.9f * k;
            s.DotR = 2.2f * k;
            s.LiftInk = Steel;
            s.LiftEdge = 0.45f;
            return s;
        }

        /// <summary>A lift's line is drawn straight past bends of less than this many type sizes: the ground is stretched, the rope is not.</summary>
        public const float LiftStraightEm = 2.2f, LinkStraightEm = 5f;

        /// <summary>A name's path: how far the type smooths the line it follows (type sizes to each side), the most it may turn within one type
        /// size and over the whole name (degrees).</summary>
        public const float PathSmoothEm = 1.5f, TurnPerEmDeg = 17f, TurnMaxDeg = 80f;

        /// <summary>What a place costs. Under 1 is a clean place. A name never covers another name. A place across a lift line or another trail
        /// (CostCross) costs more than any other fault together, so it is taken only when no other place is free.</summary>
        public const float CostCross = 60f, CostLiftOverTrail = 12f, CostNumberCross = 3f, CostAreaCross = 1.3f, CostGround = 3f, CostNear = 0.9f, CostHouse = 2f, CostDot = 5f, CostSteep = 0.8f, CostTurn = 1.4f,
            CostOff = 0.9f, CostBeside = 4.2f, CostLiftBeside = 9f, CostOwnCross = 2.5f, CostTwoLines = 0.3f;

        /// <summary>Above this price a trail's name becomes its number.</summary>
        public const float NameLimit = 14f;

        /// <summary>A lift's name on a station's dot or nearer to another lift: worse than any crowding, better than letters across a line. With
        /// more than CrowdNames names on one picture it costs nothing more: there a doubtful place is better than a trail without a name.</summary>
        public const float CostMisread = 20f;
        public const int CrowdNames = 100;

        /// <summary>The price of a number, of a leader to it, of no place at all, and of a place that another name must leave first.</summary>
        public const float CostDisc = 16f, CostLeader = 4f, CostLost = 200f, CostPush = 0.7f;

        /// <summary>Lengths within this many octaves have one rank.</summary>
        public const float RankStep = 0.25f;

        /// <summary>Two bases closer than this (sizes of the marker's type) share the marker of the higher rank.</summary>
        public const float BaseApartEm = 2.2f;

        /// <summary>A hidden stretch of a lift is dashed (on, period in line widths); a short one stays solid (px in type sizes).</summary>
        public const float HiddenDash = 2.2f, HiddenPeriod = 3.8f, HiddenSolidEm = 1.2f;

        /// <summary>The outline of a trail that is an area: its width against a trail's line, its alpha, the fill's alpha, its dash.</summary>
        public const float AreaLineShare = 0.75f, AreaLineAlpha = 0.75f, AreaFillAlpha = 0.09f, AreaDash = 3.2f, AreaPeriod = 5.2f;

        public const int KindTrail = 0, KindLift = 1, KindArea = 2;

        /// <summary>How a name is set (the Out records): along its line, beside its line or in its area, a number on the line, not at all.</summary>
        public const int SetAlong = 0, SetBeside = 1, SetNumber = 2, SetLost = 3;
    }
}
