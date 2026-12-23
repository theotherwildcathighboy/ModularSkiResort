// GroomDemandRules: what missed grooming costs in guests. Guests expect a groomed trail: the ski-day chance (SkiDayRules.Chance) takes one
// factor per ski area, the mean over its open trails, each weighted by its attraction (SkiResortScore.RunPart.Value: a closed trail or one
// without snow has none). A trail that asks for no groomer (natural, a glade, a bowl, a cat track) counts as 1 in that mean: nobody misses
// grooming there. The attraction score itself does not change.
// SkiOperationsSystem.GroomDemandOf feeds it; during the free season of an older city it answers 1.
// Pure (no engine types): tests/TrailBatch (TB-GD) and tests/EconomyModel.
// Engine notes: EngineNotes/SkiOperationsSystem.md, "Guests"

using System;

namespace SkiResortMod.Systems
{
    internal static class GroomDemandRules
    {
        /// <summary>A trail groomed every night, every 2nd night, every 4th night, never.</summary>
        public const float EveryNight = 1f, EverySecond = 0.95f, EveryFourth = 0.85f, Never = 0.75f;

        /// <summary>The factor of a trail that gets all of its plan (<paramref name="intervalDays"/>: TrailSnowRules.GroomIntervalDays,
        /// 0 = never).</summary>
        public static float PlanFactor(int intervalDays)
        {
            if (intervalDays <= 0)
                return Never;
            return intervalDays == 1 ? EveryNight : intervalDays <= 2 ? EverySecond : EveryFourth;
        }

        /// <summary>One trail's factor. <paramref name="asks"/>: OperationsRules.AsksForGroomer. <paramref name="share"/>: the part groomed
        /// on each of its nights (GroomPlan.Share); the part no groomer gets to counts as never groomed.</summary>
        public static float TrailFactor(bool asks, int intervalDays, float share)
        {
            if (!asks)
                return EveryNight;
            float s = share > 0f ? Math.Min(share, 1f) : 0f;   // NaN reads 0
            return Never + (PlanFactor(intervalDays) - Never) * s;
        }

        /// <summary>A ski area's mean over its open trails.</summary>
        public struct Mean
        {
            private double m_Sum, m_Weight;

            /// <summary>One trail with its attraction now (0 = closed, not served or not rated: left out).</summary>
            public void Add(double value, float factor)
            {
                if (!(value > 0.0) || double.IsInfinity(value))
                    return;
                m_Sum += value * factor;
                m_Weight += value;
            }

            /// <summary>The factor on the ski-day chance. 1 with no open trail.</summary>
            public double Factor => m_Weight > 0.0 ? m_Sum / m_Weight : 1.0;
        }

        /// <summary>The guests a factor costs, in whole percent. A loss under half a percent still reads 1, so the hub never hides one.</summary>
        public static int LossPct(double factor)
        {
            if (!(factor < 1.0))
                return 0;
            return Math.Max(1, (int)Math.Round(100.0 * (1.0 - Math.Max(0.0, factor)), MidpointRounding.AwayFromZero));
        }
    }
}
