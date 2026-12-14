// SkiFrameCost (pure part): the one Stopwatch-to-milliseconds conversion of the mod's timers. System only, so the pure files that time
// themselves (the planners, the rater, the warm-up) link it into their test hosts.

using System.Diagnostics;

namespace SkiResortMod.Systems
{
    internal sealed partial class SkiFrameCost
    {
        /// <summary>Milliseconds since a Stopwatch.GetTimestamp() reading.</summary>
        public static double Ms(long fromTicks) => TicksMs(Stopwatch.GetTimestamp() - fromTicks);

        /// <summary>Milliseconds of a Stopwatch tick count (a difference of two readings, or a sum of such differences).</summary>
        public static double TicksMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }
}
