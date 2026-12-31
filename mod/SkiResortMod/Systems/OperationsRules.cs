// OperationsRules: when the grooming shed and the pump house are needed, and which night it is. Pure (no engine types), tests/TrailBatch
// runs it headless (TB-OP). SkiOperationsSystem feeds it; the capacities are in GroomCapacityRules and SnowCapacityRules.
//   A city older than the buildings keeps its grooming and snowmaking until the ski area's next season opens:
//   SkiSetting.OperationsLastFreeKey holds the last free season (SeasonWindowRules.Key). A new city needs them from the start.

using System;

namespace SkiResortMod.Systems
{
    internal static class OperationsRules
    {
        /// <summary>SkiSetting.OperationsLastFreeKey of a new city: no season is free.</summary>
        public const int NeverFree = int.MinValue;

        /// <summary>The hour a night's number turns (noon): a night belongs to the day of its evening, before and after midnight.</summary>
        public const double NightTurnsHour = 12.0;

        /// <summary>The hour from which a night counts as over for the season's record: before the lifts open and before a shed closes for the day.</summary>
        public const double GroomCountHour = 5.0;

        /// <summary>The buildings are needed in the season with this key.</summary>
        public static bool InForce(int lastFreeKey, int seasonKey) => seasonKey > lastFreeKey;

        /// <summary>The buildings are needed in a ski area whose season has the key <paramref name="areaKey"/>: from the day its next season
        /// opens, at the latest from the day the climate's own next season opens (<paramref name="climateKey"/>). From that day on no
        /// change of the months gives a free season back. The hub names the month: SeasonWindowRules.FreeUntilMonth.</summary>
        public static bool InForceFor(int lastFreeKey, int areaKey, int climateKey) => InForce(lastFreeKey, Math.Max(areaKey, climateKey));

        /// <summary>What a city stores when it has no value yet: a new one is never free, a loaded one is free in the season it is in.</summary>
        public static int FirstValue(bool newCity, int seasonKey) => newCity ? NeverFree : seasonKey;

        /// <summary>The number of the night: the day count (SkiDayRules.DayKey) of its evening. It rises by one a day, over the New Year
        /// too, and is the same before and after a load.</summary>
        public static int NightOf(int dayKey, double hour) => hour < NightTurnsHour ? dayKey - 1 : dayKey;

        /// <summary>A trail takes a groomer's time: a groomed piste the player has not closed. A closed one is still driven over.</summary>
        public static bool AsksForGroomer(byte kind, int flags)
        {
            RunFeatures f = TrailRules.FeaturesOf(kind, flags);
            return f.Groomed && f.IsPiste && !TrailRules.PlayerClosed(flags);
        }

        /// <summary>A trail still under its opening bar: not open, and not enough of it covered to open in the morning.</summary>
        public static bool UnderBar(bool open, float openShare, float openAtShare) => !open && !(openShare >= openAtShare);
    }
}
