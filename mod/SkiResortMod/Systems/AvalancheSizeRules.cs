// The avalanche sizes 1 to 5 on trails (after the EAWS scale): how a slide's size is rolled and what each size does. Pure:
// System + Unity.Mathematics, linked into tests/ResortBatch (AV-Z*) and tests/TrailBatch.
//   Roll    small slides are common, large ones rare; danger and snow load shift the odds up (Odds). The slope caps the result: a size
//           needs a path longer than the next smaller size runs, and enough drop (MaxSize).
//   Table   runout, width, buildings, roads and lifts, clear time, pile and cloud by size (Of).
// A slide saved without a size (1.0.0 to 1.1.3) is a size 3. The numbers' sources: EngineNotes/AvalancheSizeRules.md.

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The height a path loses after so many meters of it (MaxSize).</summary>
    internal interface ISlideDrop
    {
        float DropAt(float m);
    }

    internal struct FuncDrop : ISlideDrop
    {
        public Func<float, float> At;
        public float DropAt(float m) => At(m);
    }

    internal static class AvalancheSizeRules
    {
        public const byte Min = 1, Max = 5, Legacy = 3;
        public const byte Large = 4;   // from this size on the news calls it very large
        public const double LoadMost = 1.5;

        private struct Row
        {
            public float Share, RunoutM, WidthM, MarginM, DropM, ClearPatrolH, ClearH;
            public int Buildings;
        }

        /// <summary>The table. Share: how often at Odds 1. MarginM: the reach past the deposit. DropM: the least height drop.
        /// Code, not a static array: the map scan's Burst job reads it too.</summary>
        private static Row Of(byte size)
        {
            switch (math.clamp((int)size, Min, Max))
            {
                case 1: return new Row { Share = 0.50f, RunoutM = 60f, WidthM = 15f, MarginM = 0f, DropM = 0f, ClearPatrolH = 2f, ClearH = 2f, Buildings = 0 };
                case 2: return new Row { Share = 0.30f, RunoutM = 120f, WidthM = 25f, MarginM = 10f, DropM = 25f, ClearPatrolH = 6f, ClearH = 12f, Buildings = 0 };
                case 3: return new Row { Share = 0.15f, RunoutM = 250f, WidthM = 40f, MarginM = 20f, DropM = 50f, ClearPatrolH = 12f, ClearH = 36f, Buildings = 1 };
                case 4: return new Row { Share = 0.04f, RunoutM = 450f, WidthM = 60f, MarginM = 20f, DropM = 100f, ClearPatrolH = 24f, ClearH = 48f, Buildings = 3 };
                default: return new Row { Share = 0.01f, RunoutM = 800f, WidthM = 90f, MarginM = 20f, DropM = 180f, ClearPatrolH = 48f, ClearH = 72f, Buildings = 5 };
            }
        }

        /// <summary>The longest runout below the start zone (m).</summary>
        public static float RunoutM(byte size) => Of(size).RunoutM;

        /// <summary>The deposit's half width (m) on a slide <paramref name="lengthM"/> long: half the size's width, less on a short slide
        /// (AvalancheSlabRules.MinAspect).</summary>
        public static float HalfWidthM(byte size, float lengthM) =>
            math.min(0.5f * Of(size).WidthM, math.max(AvalancheSlabRules.HalfMinM, 0.5f * math.max(0f, lengthM) / AvalancheSlabRules.MinAspect));

        /// <summary>No trail slide hits anything farther than its half width and this from its runout (m). Within it the snow decides (SlideSnow).</summary>
        public static float MarginM(byte size) => Of(size).MarginM;

        /// <summary>The least height drop (m) of a slide this large.</summary>
        public static float DropM(byte size) => Of(size).DropM;

        /// <summary>How high over the ground (m) the moving front of a slide still hits a road or track deck: 12 m for size 4, 22 m for size 5,
        /// 0 for the smaller ones, which pass below (HazardWorldRules.ClearanceM).</summary>
        public static float DeckReachM(byte size) => size < Large ? 0f : size == Large ? 12f : 22f;

        /// <summary>The buildings a slide destroys at most.</summary>
        public static int Buildings(byte size) => Of(size).Buildings;

        /// <summary>A size 1 slide is a sluff: it closes no lift, puts no debris on a road and hurts nobody.</summary>
        public static bool Harms(byte size) => size > Min;

        /// <summary>Game hours the debris lies, with or without an active patrol building in the ski area at the slide.</summary>
        public static double ClearHours(byte size, bool patrolActive) => patrolActive ? Of(size).ClearPatrolH : Of(size).ClearH;

        /// <summary>How the odds of the larger sizes shift: 0.6 on a barely dangerous slope without snow load, 1.8 at the highest danger with a
        /// load of 1 (SlopeLoadRules.HighM). Each size's share is multiplied by this once per step above size 1.</summary>
        public static double Odds(double h, double load)
        {
            double x = 0.5 * math.saturate((h - HazardSlideRules.SlideFrom) / HazardSlideRules.SlideSpan) + 0.5 * math.clamp(load, 0.0, LoadMost);
            return math.isfinite(x) ? 0.6 + 1.2 * x : 0.6;
        }

        /// <summary>The share of <paramref name="size"/> among the slides at these odds.</summary>
        public static double ShareOf(byte size, double odds)
        {
            double sum = 0.0, own = 0.0, w = 1.0;
            for (byte s = Min; s <= Max; s++, w *= odds)
            {
                sum += Of(s).Share * w;
                if (s == size)
                    own = Of(s).Share * w;
            }
            return own / sum;
        }

        /// <summary>The size for a dice in [0, 1).</summary>
        public static byte Roll(double h, double load, double dice)
        {
            double odds = Odds(h, load), at = 0.0;
            for (byte s = Min; s < Max; s++)
            {
                at += ShareOf(s, odds);
                if (dice < at)
                    return s;
            }
            return Max;
        }

        /// <summary>The size dice from saved facts: the trail's top (cm), the day key and the hour (0 for a morning slide).</summary>
        public static double Dice(int topXCm, int topZCm, int dayKey, int hour) =>
            HazardSlideRules.Fmix32(math.hash(new int4(topXCm, topZCm, dayKey, 0x5A17 + hour))) / 4294967296.0;

        /// <summary>The largest size this slope can carry: <paramref name="pathM"/> = the longest slide's path from the release to its end,
        /// <paramref name="dropAt"/> = the height lost after so many meters of it.</summary>
        public static byte MaxSize(float pathM, Func<float, float> dropAt)
        {
            var drop = new FuncDrop { At = dropAt };
            return MaxSize(pathM, ref drop);
        }

        public static byte MaxSize<D>(float pathM, ref D drop) where D : struct, ISlideDrop
        {
            byte size = Min;
            for (byte s = 2; s <= Max; s++)
            {
                if (pathM - SlideStartZoneM <= RunoutM((byte)(s - 1)) || !(drop.DropAt(math.min(pathM, PathM(s))) >= Of(s).DropM))
                    break;
                size = s;
            }
            return size;
        }

        public const float SlideStartZoneM = 30f;   // the runout counts from there (SlidePathRules.StartZoneM)

        /// <summary>The longest path (m) of a slide of this size, start zone included.</summary>
        public static float PathM(byte size) => SlideStartZoneM + RunoutM(size);
    }
}
