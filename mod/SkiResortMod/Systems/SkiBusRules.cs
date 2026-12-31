// The rules of a Ski Bus Stop: the coach bill, the hill lodge it serves, the coach's hill end, and what a verdict means for them.
// The timetable is SkiBusRideRules, the vehicle SkiCoachSystem, the money SkiBusChargeSystem. The prefab and the code still say "depot".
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

        /// <summary>The coach runs, and is paid, while the stop works: whether a ski day may start there now does not matter.</summary>
        public static bool IsBilled(SkiDayRules.LodgeReject verdict) => verdict == SkiDayRules.LodgeReject.None || verdict == SkiDayRules.LodgeReject.NoBusRun;

        /// <summary>The hill lodge of a stop: the nearest one where a ski day can begin (<paramref name="takesArrivals"/>). Only an area without one uses the nearest of
        /// the others, a merged building or a lodge up the mountain: nobody starts a day there on his own, and it is often farther from the lifts.</summary>
        public static bool IsBetterHill(bool takesArrivals, float distanceM, bool bestTakes, float bestM) =>
            distanceM < float.PositiveInfinity && (takesArrivals == bestTakes ? distanceM < bestM : takesArrivals);

        /// <summary>A hill lodge without a road (a Mountain Hut, a Swanky Summit Lodge up the hill) gets its coach end at the nearest road
        /// within this straight distance (m) of it. Farther, the coach takes the fallback end: the nearest billed lodge with a road.</summary>
        public const float CoachRoadRadiusM = 400f;

        /// <summary>Where the coach has its hill end. Station = a Ski Bus Station next to a hill lodge. HillLodge = the hill lodge itself (it has a road).
        /// RoadNearHill = the road nearest the hill lodge (within CoachRoadRadiusM). OtherLodge = the nearest billed lodge with a road (the
        /// fallback). None = no coach.</summary>
        public enum CoachEndKind : byte { None = 0, HillLodge = 1, RoadNearHill = 2, OtherLodge = 3, Station = 4 }

        /// <summary>The coach's hill end. <paramref name="station"/>: the ski area has a drop-off. <paramref name="hillLodge"/>: the depot has a hill lodge (the one the guests and the bill use).
        /// <paramref name="hillHasRoad"/>: it has a road edge. <paramref name="roadDistanceM"/>: the straight xz distance from the hill lodge to
        /// the nearest road point a coach can drive to (+inf or NaN: none found). <paramref name="otherLodgeWithRoad"/>: a billed lodge with
        /// a road exists (the fallback). The bill never reads this.</summary>
        public static CoachEndKind CoachEnd(bool station, bool hillLodge, bool hillHasRoad, float roadDistanceM, bool otherLodgeWithRoad)
        {
            if (station)
                return CoachEndKind.Station;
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

        /// <summary>The working stops of one ski area, with a road and without. FirstNoRoad = the index of the first one, -1 without one.</summary>
        public struct AreaDepots
        {
            public int WithRoad, NoRoad, FirstNoRoad;
        }

        /// <summary>The stops of an area by their road (one entry per working stop). Without a road no coach comes, so such a stop has its own hub
        /// row.</summary>
        public static AreaDepots DepotsOf(IReadOnlyList<bool> hasRoad)
        {
            var d = new AreaDepots { FirstNoRoad = -1 };
            for (int i = 0; i < hasRoad.Count; i++)
            {
                if (hasRoad[i])
                    d.WithRoad++;
                else if (d.NoRoad++ == 0)
                    d.FirstNoRoad = i;
            }
            return d;
        }
    }
}
