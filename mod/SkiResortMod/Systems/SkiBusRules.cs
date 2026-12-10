// The Ski Bus Depot's pure rules: the coach bill, the hill lodge a depot serves, what a claim verdict means for the bill and the hub.
// The depot itself is a claim target (SkiDayRules.CheckDepot). Nothing here moves a vehicle: the visual coach (SkiCoachSystem) reads
// SkiDaySystem.CopyDepots and asks CoachEnd where its far end is (T153).
// Pure file: System, System.Collections.Generic and Unity.Mathematics only (tests/ResortBatch links it).
// Engine notes: EngineNotes/SkiBusChargeSystem.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiBusRules
    {
        /// <summary>The coach bill per depot per month: this much, plus <see cref="BillPerKmPerMonth"/> per straight-line km to the hill lodge.</summary>
        public const float BillFixedPerMonth = 1500f;
        public const float BillPerKmPerMonth = 300f;

        /// <summary>The monthly bill of one depot <paramref name="distanceM"/> from its hill lodge. A distance that is not finite or
        /// not above 0 bills the fixed part only.</summary>
        public static float MonthlyBill(float distanceM)
        {
            float km = distanceM > 0f && !float.IsInfinity(distanceM) ? distanceM / 1000f : 0f;
            return BillFixedPerMonth + BillPerKmPerMonth * km;
        }

        /// <summary>The coach runs while the depot passes its claim check. NoLeisureTag keeps it running: a Tourism Overhaul gate is the
        /// busy park's temporary state (SkiDaySystem step A keeps such a lodge counted too), not a depot that went away.</summary>
        public static bool IsBilled(SkiDayRules.LodgeReject verdict)
            => verdict == SkiDayRules.LodgeReject.None || verdict == SkiDayRules.LodgeReject.NoLeisureTag;

        /// <summary>The depot stands but can send nobody up: the hub's one depot problem row.</summary>
        public static bool CannotWork(SkiDayRules.LodgeReject verdict)
            => verdict == SkiDayRules.LodgeReject.NoHillLodge || verdict == SkiDayRules.LodgeReject.NoRoad;

        /// <summary>T153: a hill lodge without a road (a Mountain Hut, a Swanky Summit Lodge up the hill) gets its coach end at the nearest road
        /// within this straight distance (m) of it. Farther, the coach keeps the old end: the nearest billed lodge with a road.</summary>
        public const float CoachRoadRadiusM = 400f;

        /// <summary>T153: where the visual coach turns around at the far end. HillLodge = the hill lodge itself (it has a road).
        /// RoadNearHill = the road nearest the hill lodge (within CoachRoadRadiusM). OtherLodge = the nearest billed lodge with a road (the
        /// rule before T153). None = no coach.</summary>
        public enum CoachEndKind : byte { None = 0, HillLodge = 1, RoadNearHill = 2, OtherLodge = 3 }

        /// <summary>T153: the coach's far end. <paramref name="hillLodge"/>: the depot has a hill lodge (the one the guests and the bill use).
        /// <paramref name="hillHasRoad"/>: it has a road edge. <paramref name="roadDistanceM"/>: the straight xz distance from the hill lodge to
        /// the nearest road point a coach can drive to (+inf or NaN: none found). <paramref name="otherLodgeWithRoad"/>: a billed lodge with
        /// a road exists (today's fallback). The coach stays a visual: guests and the bill never read this.</summary>
        public static CoachEndKind CoachEnd(bool hillLodge, bool hillHasRoad, float roadDistanceM, bool otherLodgeWithRoad)
        {
            if (hillLodge && hillHasRoad)
                return CoachEndKind.HillLodge;
            if (hillLodge && roadDistanceM >= 0f && roadDistanceM <= CoachRoadRadiusM)
                return CoachEndKind.RoadNearHill;
            return otherLodgeWithRoad ? CoachEndKind.OtherLodge : CoachEndKind.None;
        }

        /// <summary>The index of the position nearest <paramref name="from"/> in straight xz distance. The first wins a tie. A position
        /// that is not finite never wins. The value is -1 for an empty list. <paramref name="distanceM"/> = its distance, +inf when
        /// -1.</summary>
        public static int NearestIndex(float2 from, IReadOnlyList<float2> positions, out float distanceM)
        {
            int best = -1;
            distanceM = float.PositiveInfinity;
            for (int i = 0; i < positions.Count; i++)
            {
                float d = SkiDayRules.DistanceXZ(from, positions[i]);
                if (d < distanceM)
                {
                    distanceM = d;
                    best = i;
                }
            }
            return best;
        }
    }
}
