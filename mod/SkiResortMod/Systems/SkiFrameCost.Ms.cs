// SkiFrameCost (pure part): the one Stopwatch-to-milliseconds conversion of the mod's timers and the cost lines' pure clauses. System only,
// so the pure files that time themselves (the planners, the rater, the warm-up) link it into their test hosts.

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

    /// <summary>The garbage collector between a Begin and a Text on one thread: GC.CollectionCount(0) and, when asked, the managed heap in
    /// use (GC.GetTotalMemory(false): no collection forced). A heap that shrank names a collection the count did not show.</summary>
    internal struct SkiGcProbe
    {
        private int m_Count;
        private long m_Heap;   // -1 = not read

        public static SkiGcProbe Begin(bool heap) =>
            new SkiGcProbe { m_Count = System.GC.CollectionCount(0), m_Heap = heap ? System.GC.GetTotalMemory(false) : -1L };

        /// <summary>"0 garbage collection(s), managed heap 812.4 -> 812.6 MB" (the heap clause only when Begin read it).</summary>
        public string Text() => Text(System.GC.CollectionCount(0) - m_Count, m_Heap, m_Heap >= 0 ? System.GC.GetTotalMemory(false) : -1L);

        /// <summary>The line clause from the numbers (pure; ResortBatch GC-1).</summary>
        public static string Text(int collections, long heapBefore, long heapAfter)
        {
            string text = collections.ToString(System.Globalization.CultureInfo.InvariantCulture) + " garbage collection(s)";
            if (heapBefore < 0 || heapAfter < 0)
                return text;
            text += System.FormattableString.Invariant($", managed heap {heapBefore / 1048576.0:F1} -> {heapAfter / 1048576.0:F1} MB");
            return heapAfter < heapBefore ? text + " (it shrank: the collector freed memory)" : text;
        }
    }

    /// <summary>The skier system's spines section split, for its spike line: the spine sync (the run build and the repack inside it), the
    /// run graph (its geometry and open pass), the lift feed. The time of a part that its own sub-timers do not cover is "the rest".</summary>
    internal sealed class SkiSpineSplit
    {
        public double SyncMs, RunBuildMs, RepackMs, GraphMs, GeometryMs, OpenMs, FeedMs;

        public void Clear() => SyncMs = RunBuildMs = RepackMs = GraphMs = GeometryMs = OpenMs = FeedMs = 0.0;

        /// <summary>"spines: sync 0.12 (run build 0.00, repack 0.05, the rest 0.07), graph 1.20 (geometry 0.34, open pass 0.75, the rest
        /// 0.11), lift feed 0.00 ms" (ResortBatch GC-2).</summary>
        public string Text() =>
            System.FormattableString.Invariant($"spines: sync {SyncMs:F2} (run build {RunBuildMs:F2}, repack {RepackMs:F2}, the rest ") +
            System.FormattableString.Invariant($"{SyncMs - RunBuildMs - RepackMs:F2}), graph {GraphMs:F2} (geometry {GeometryMs:F2}, open pass {OpenMs:F2}, ") +
            System.FormattableString.Invariant($"the rest {GraphMs - GeometryMs - OpenMs:F2}), lift feed {FeedMs:F2} ms");
    }
}
