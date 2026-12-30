// Where the buses of a Ski Bus Stop stand, at the stop and at the lodge: one behind the other beside the road, each at its own place.
// Place 0 is the middle of the lot's front edge, where the game's own buses pull over. The others lie on the same line along the road, before
// and behind it, and only where a whole bus fits between the two crossings of that piece of road.
// Pure file: System only (tests/ResortBatch "bus places"). SkiCoachSystem.Places.cs makes them. Engine notes: EngineNotes/SkiCoachSystem.md

using System;

namespace SkiResortMod.Systems
{
    public static class SkiBusPlaceRules
    {
        /// <summary>Meters between two buses, and between a bus and the end of the road piece. The crossings begin there.</summary>
        public const float GapM = 2.7f, MarginM = 2f;

        /// <summary>A bus leaves its lane this far before its place, so it gets there in a flat curve and stands along the road.</summary>
        public const float PullInM = 8f;

        /// <summary>A lot that is farther from its lane than this has place 0 only: the road beside it is not a street with a sidewalk.</summary>
        public const float MostSideM = 20f;

        /// <summary>The places 1 and up, in meters along the lane. <paramref name="frontM"/>: place 0. Behind it first, then ahead of it. Returns how
        /// many there are, with place 0 (1 to <paramref name="into"/>.Length + 1).</summary>
        public static int Along(float frontM, float laneM, float busM, float[] into)
        {
            int places = 1;
            float step = busM + GapM, half = busM * 0.5f + MarginM;
            if (!(busM > 1f) || !(laneM > 0f) || float.IsInfinity(laneM) || float.IsNaN(frontM))
                return places;
            for (int k = 1; places <= into.Length && k <= into.Length; k++)
                for (int side = -1; side <= 1 && places <= into.Length; side += 2)
                {
                    float at = frontM + side * k * step;
                    if (at >= half && at <= laneM - half)
                        into[places++ - 1] = at;
                }
            return places;
        }

        /// <summary>Meters from the lane to the places 1 and up. Place 0 stands half on its own lot. The others stand beside other lots, so they keep to the
        /// sidewalk, and never in the lane.</summary>
        public static float Side(float frontSideM, float busWidthM) => Math.Max(frontSideM - busWidthM * 0.5f - 0.2f, Math.Min(frontSideM, busWidthM));

        /// <summary>Where a bus leaves the lane: the curve position <see cref="PullInM"/> before its place (<paramref name="place"/>), never back behind
        /// <paramref name="from"/>, where it comes from. The places keep more than that from the lane's ends.</summary>
        public static float PullIn(float place, float from, float to, float laneM)
        {
            float way = to < from ? -1f : 1f, at = Math.Max(0f, Math.Min(1f, place - way * PullInM / Math.Max(1f, laneM)));
            return way > 0f ? Math.Max(from, at) : Math.Min(from, at);
        }
    }
}
