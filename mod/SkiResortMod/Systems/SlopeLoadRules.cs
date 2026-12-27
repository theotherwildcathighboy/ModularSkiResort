// The snow load of a trail's start zone: the snow that fell since the zone last slid or was blasted. It settles, and it thaws.
//   Danger   AvalancheRules reads the last 24 hours. It alone says when a slide can come and when the patrol closes a trail.
//   Load     says how large the slide is. On a trail that nobody controls it also raises the chance of one that the danger allows.
//   Release  the patrol and the cannons clear a zone from RoutineM on, before the lifts open. One day of snow cannot reach HighM from there.
//            From HighM on a blast brings a real slide down (BlastSize). A covered trail gets there only when the player kept its snow (Capped).
// Meters are snow as it falls (RunSnowRules.MapAddPerPrecipHourM an hour), from the same year table as the danger.
// Pure file (RunSnowRules, AvalancheRules), linked into tests/ResortBatch (AV-W1..AV-W5). Engine notes: EngineNotes/SlopeLoadRules.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What happens on a trail with a high snow load. bindings.ts SNOW_LOAD. APPEND ONLY.</summary>
    public enum LoadHold : byte
    {
        Bare = 0,      // nobody clears it: no patrol and no cannon
        Auto = 1,      // closed: nothing stands in the way, so the blast comes before the lifts open
        Asks = 2,      // closed: the slide reaches a building, a road, a track or a lift, so the player decides
        Kept = 3,      // closed: the player keeps it closed
        Ordered = 4,   // closed: the blast comes when nobody is in the way
        Closed = 5,    // the player closed the trail: no blast while it is closed
    }

    /// <summary>What the player approved with an order: the things in the way, the size and the price that the hub showed. Later counts never change it, so
    /// a slide that gets smaller and then larger again asks no second time. The default is no order (also after a load: the save has only the choice).</summary>
    public readonly struct LoadOrder<TPath> where TPath : class
    {
        public readonly TPath Path;
        public readonly int Size, Cost;

        public LoadOrder(TPath path, int size, int cost)
        {
            Path = path;
            Size = size;
            Cost = cost;
        }

        /// <summary>The blast now does more, or costs more, than the player approved. <paramref name="hasNew"/>: something is in the way that is not in the
        /// approved path.</summary>
        public bool Exceeded(System.Func<TPath, bool> hasNew, int size, int cost) => Path == null || SlopeLoadRules.MoreThanShown(hasNew(Path), size, Size, cost, Cost);
    }

    public static class SlopeLoadRules
    {
        public const float RoutineM = 1f, HighM = 9f, Size4M = 10.5f, Size5M = 12f, MostM = 16f;
        public const float KeepPerHour = 0.98964f;       // exp(-1/96): a game day takes about 22 %
        public const float ThawM = 0.15f;                // an hour, for each degree above freezing + AvalancheRules.WarmAboveC
        public const byte LargeSize = 3;                 // from this size on a blast does what a natural slide does
        public const byte TrailsFromSize = 4;            // from this size on an open trail in the way needs a question
        public const float ChanceFromM = 0.5f * HighM;
        public const double ChanceMost = 3.0;            // the factor on a natural slide's chance at Size5M
        public const double HoldHours = 1.5;             // a held trail stays closed this long after the last hourly pass
        public const float CapM = HighM - 0.01f;         // the most on a covered trail without the player's own choice
        public const int GapHours = 2;                   // more hours without a pass: the avalanches were off

        /// <summary>The load after one more hour.</summary>
        public static float Hour(float loadM, bool snows, float overThawC)
        {
            float m = loadM * KeepPerHour + (snows ? RunSnowRules.MapAddPerPrecipHourM : 0f) - (overThawC > 0f ? ThawM * overThawC : 0f);
            return m > 0f ? math.min(m, MostM) : 0f;   // NaN gives 0
        }

        /// <summary>The load at the hour <paramref name="hourNow"/> of the year's table, from the load at <paramref name="lastHour"/>.</summary>
        public static float Until(float loadM, int lastHour, int hourNow, float[] precip, float[] ambient, float startY, float baseHeightM, float lapsePerM, float freezingC)
        {
            int n = precip == null || ambient == null || precip.Length != ambient.Length ? 0 : precip.Length;
            if (n == 0)
                return loadM;
            for (int k = ((hourNow - lastHour) % n + n) % n - 1; k >= 0; k--)
            {
                int h = ((hourNow - k) % n + n) % n;
                loadM = Hour(loadM, RunSnowRules.MapAddHour(precip[h], ambient[h], startY, baseHeightM, lapsePerM, freezingC),
                    ambient[h] - (startY - baseHeightM) * lapsePerM - freezingC - AvalancheRules.WarmAboveC);
            }
            return loadM;
        }

        /// <summary>The table hours from the last count to <paramref name="hourNow"/>.</summary>
        public static int HoursSince(int lastHour, int hourNow, int tableHours) => tableHours <= 0 ? 0 : ((hourNow - lastHour) % tableHours + tableHours) % tableHours;

        /// <summary>A covered trail keeps a high load only as the result of the player's own choice, a morning that stays closed (<paramref name="skipped"/>).
        /// The load of a new patrol's or cannon's trail, of one that comes back from under debris and of one whose hours were not counted stops just under
        /// HighM, so the next clearing is a small release. <paramref name="large"/>: a large slide can come down at all. Without it nothing builds up.</summary>
        public static float Capped(float loadM, bool covered, bool skipped, bool large, int hoursSince) =>
            loadM < HighM || (large && hoursSince <= GapHours && (!covered || skipped)) ? loadM : CapM;

        /// <summary>The size of the slide that a blast brings down. Under LargeSize it is the small release that harms nothing.</summary>
        public static byte BlastSize(float loadM) => (byte)(loadM >= Size5M ? 5 : loadM >= Size4M ? 4 : loadM >= HighM ? LargeSize : 1);

        /// <summary>What is left after a slide of <paramref name="size"/>: a small one takes only a part.</summary>
        public static float Left(float loadM, byte size) => size >= LargeSize ? 0f : loadM * (size == 2 ? 0.25f : 0.5f);

        /// <summary>The load term of the size roll (AvalancheSizeRules.Odds): 1 at HighM.</summary>
        public static double SizeLoad(float loadM) => math.clamp((double)loadM / HighM, 0.0, AvalancheSizeRules.LoadMost);

        /// <summary>The factor on the chance of a natural slide where nobody controls the snow: 1 up to ChanceFromM, ChanceMost from Size5M on.</summary>
        public static double ChanceFactor(float loadM) => 1.0 + (ChanceMost - 1.0) * math.saturate((loadM - ChanceFromM) / (double)(Size5M - ChanceFromM));

        /// <summary>A trail with a high load. <paramref name="covered"/>: a patrol or a cannon works for it. <paramref name="closed"/>: the player closed it.
        /// <paramref name="clear"/>: nothing in the way needs a question.</summary>
        public static LoadHold StateOf(bool covered, bool closed, bool ordered, bool kept, bool clear) =>
            !covered ? LoadHold.Bare : closed ? LoadHold.Closed : ordered ? LoadHold.Ordered : kept ? LoadHold.Kept : clear ? LoadHold.Auto : LoadHold.Asks;

        /// <summary>The state itself closes the trail.</summary>
        public static bool Holds(LoadHold state) => state != LoadHold.Bare && state != LoadHold.Closed;

        /// <summary>The order of the counts, the highest first: a blast that the player ordered, one that waits for the count or the player, a trail that
        /// stays closed anyway, the others.</summary>
        public static int CountRank(LoadHold state) => state == LoadHold.Ordered ? 3 : state == LoadHold.Kept ? 1 : Holds(state) ? 2 : 0;

        /// <summary>Something is in <paramref name="now"/> that the player did not see.</summary>
        public static bool AnyNew<T>(IReadOnlyList<T> now, ICollection<T> seen)
        {
            for (int i = 0; i < now.Count; i++)
                if (!seen.Contains(now[i]))
                    return true;
            return false;
        }

        /// <summary>The blast does more, or costs more, than the hub showed when the player ordered it: ask again.</summary>
        public static bool MoreThanShown(bool anyNew, int size, int sizeShown, int cost, int costShown) => anyNew || size > sizeShown || cost > costShown;

        /// <summary>A trail that waits for its large release stays closed, as under the patrol's control.</summary>
        public static HazardState Held(HazardState s, uint now, int dayKey)
        {
            s.Flags = (s.Flags & ~AvalancheRules.OwnMask) | AvalancheRules.FlagControlToday;
            s.DayKey = dayKey;
            s.UntilFrame = AvalancheRules.Later(s.UntilFrame, AvalancheRules.FrameIn(now, HoldHours), now);
            return s;
        }
    }
}
