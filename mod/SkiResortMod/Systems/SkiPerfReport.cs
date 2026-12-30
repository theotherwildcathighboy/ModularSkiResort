// The always-on perf self-report: one "Perf [self-report]" line every 5 real minutes in a city, with Options > Diagnostics off too, so a
// player's log alone answers "is the mod the cost". Pure (no ECS, no Game types), main thread only, nothing allocated per frame:
//   * SkiPerfMeter.Begin / End: every system of ours times its OnUpdate (the body is OnUpdateBody) into its own slot and the frame total.
//   * SkiPerfMeter.Pass: a named periodic pass (a census build, a loop-cache rebuild, ...) reports its ms.
//   * SkiPerfReportSystem closes each rendered frame (TakeFrameTicks, SkiPerfWindow.AddFrame) and writes the line (SkiPerfWindow.Format).
// Test host: tests/BindingBatch (PerfReportTests.cs).

using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SkiResortMod.Systems
{
    /// <summary>The named periodic passes of the report, by their largest ms in the window. The system that runs a pass is timed as a whole
    /// anyway; the pass names the work inside it.</summary>
    public enum PerfPass : byte
    {
        CensusBuild,
        ChairRebuild,
        TramRebuild,
        OwnershipSweep,
        AttractivenessRecompute,
        SkierGraph,
        PassSaleSlice,
        Count,
    }

    /// <summary>What the line counts besides the timers (read by the system when it writes).</summary>
    public struct PerfCounts
    {
        public int Entities;
        public int Signs, Runs, Trails, Lifts, Chairs, Riders;
        public bool BurstOn;
        public int Gen0, Gen1, Gen2;   // garbage collections in the window, per generation (a gen2 collection counts in gen0 and gen1 too)
        /// <summary>GC.GetTotalMemory(false) at the window's start and at the write, MB (0 = unknown, then left out of the line). With the
        /// collection counts it shows a player's GC rate and how large the stop-the-world mark is.</summary>
        public double HeapStartMb, HeapEndMb;
    }

    public static class SkiPerfMeter
    {
        /// <summary>System slots; a name past the last shares the last slot ("other systems").</summary>
        public const int MaxSystems = 256;

        /// <summary>The window the report system reads and resets. Main thread.</summary>
        public static readonly SkiPerfWindow Window = new SkiPerfWindow(MaxSystems);

        private static long s_FrameTicks;

        // An update slower than this (1 ms) is asked whether a garbage collection fell into it.
        private static readonly long s_AskTicks = Stopwatch.Frequency / 1000;
        private static int s_Collections;

        public static long Begin()
        {
            s_Collections = GC.CollectionCount(0);
            return Stopwatch.GetTimestamp();
        }

        private static long s_Excluded;

        /// <summary>Takes ticks of a diagnostics measurement off the running system update (the next End).</summary>
        public static void Exclude(long ticks) => s_Excluded += ticks;

        /// <summary>One system update ends. <paramref name="slot"/> is the system's own field: 0 until this registers it (once), then its
        /// window slot + 1.</summary>
        public static void End(ref int slot, string name, long t0)
        {
            long ticks = Stopwatch.GetTimestamp() - t0 - s_Excluded;
            s_Excluded = 0;
            if (slot == 0)
                slot = Window.Register(name) + 1;
            s_FrameTicks += ticks;
            Window.AddSystem(slot - 1, ticks, ticks > s_AskTicks && GC.CollectionCount(0) != s_Collections);
        }

        public static void Pass(PerfPass pass, double ms) => Window.AddPass(pass, ms);

        /// <summary>The rendered frame ends: our systems' ticks since the last call, then zero.</summary>
        public static long TakeFrameTicks()
        {
            long t = s_FrameTicks;
            s_FrameTicks = 0;
            return t;
        }

        public static double TicksMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }

    /// <summary>One report window: our main-thread ms per rendered frame (sum, max, a histogram for the 99th percentile), the whole frame
    /// time (mean, the worst and its game time), the sim speed per frame, each system's total and largest update, each named pass's
    /// largest ms. Arrays are sized once; Reset keeps the registered names.</summary>
    public sealed class SkiPerfWindow
    {
        // Histogram of our ms per frame: 0.01 ms steps to 2 ms, 0.1 ms steps to 20 ms, 1 ms steps to 200 ms, then one overflow bucket.
        private const int FineBuckets = 200, MidBuckets = 180, CoarseBuckets = 180;
        public const int Buckets = FineBuckets + MidBuckets + CoarseBuckets + 1;

        private readonly string[] m_Names;
        private int m_NameCount;
        private readonly long[] m_SysTicks, m_SysMaxTicks;
        private int m_Stopped, m_StoppedSlot;   // updates with a garbage collection in them, and the longest one
        private long m_StoppedTicks;
        private readonly int[] m_Hist = new int[Buckets];
        private readonly double[] m_PassMax = new double[(int)PerfPass.Count];
        private readonly int[] m_PassCount = new int[(int)PerfPass.Count];
        private readonly int[] m_SpeedFrames = new int[4];

        public int Frames { get; private set; }
        public double ModSumMs { get; private set; }
        public double ModMaxMs { get; private set; }
        public double FrameSumMs { get; private set; }
        public double WorstFrameMs { get; private set; }
        /// <summary>The worst frame came while paused (a player's freeze while paused shows as such).</summary>
        public bool WorstPaused { get; private set; }
        /// <summary>Frames over HitchMs in the window, and how many of them were paused.</summary>
        public int Hitches { get; private set; }
        public int HitchesPaused { get; private set; }
        public const double HitchMs = 250.0;
        public int WorstMonthKey { get; private set; } = -1;
        public int WorstMinute { get; private set; } = -1;

        public SkiPerfWindow(int maxSystems)
        {
            int n = maxSystems < 1 ? 1 : maxSystems;
            m_Names = new string[n];
            m_SysTicks = new long[n];
            m_SysMaxTicks = new long[n];
        }

        /// <summary>Systems registered so far (slots in use).</summary>
        public int Systems => m_NameCount;

        /// <summary>The slot of a new system name; past the last slot every name shares it.</summary>
        public int Register(string name)
        {
            if (m_NameCount < m_Names.Length)
            {
                m_Names[m_NameCount] = name;
                return m_NameCount++;
            }
            m_Names[m_Names.Length - 1] = "other systems";
            return m_Names.Length - 1;
        }

        /// <summary>A new window. The names stay registered.</summary>
        public void Reset()
        {
            Array.Clear(m_SysTicks, 0, m_SysTicks.Length);
            Array.Clear(m_SysMaxTicks, 0, m_SysMaxTicks.Length);
            Array.Clear(m_Hist, 0, m_Hist.Length);
            Array.Clear(m_PassMax, 0, m_PassMax.Length);
            Array.Clear(m_PassCount, 0, m_PassCount.Length);
            Array.Clear(m_SpeedFrames, 0, m_SpeedFrames.Length);
            m_Stopped = m_StoppedSlot = 0;
            m_StoppedTicks = 0;
            Frames = 0;
            ModSumMs = ModMaxMs = FrameSumMs = WorstFrameMs = 0.0;
            WorstPaused = false;
            Hitches = HitchesPaused = 0;
            WorstMonthKey = WorstMinute = -1;
        }

        /// <summary>One update. <paramref name="collected"/>: the game's garbage collector stopped every thread in it. It strikes whoever runs at that moment,
        /// so the time says nothing about the system and is told apart.</summary>
        public void AddSystem(int slot, long ticks, bool collected = false)
        {
            if ((uint)slot >= (uint)m_SysTicks.Length)
                return;
            m_SysTicks[slot] += ticks;
            if (collected)
            {
                m_Stopped++;
                if (ticks > m_StoppedTicks)
                {
                    m_StoppedTicks = ticks;
                    m_StoppedSlot = slot;
                }
                return;
            }
            if (ticks > m_SysMaxTicks[slot])
                m_SysMaxTicks[slot] = ticks;
        }

        public void AddPass(PerfPass pass, double ms)
        {
            int p = (int)pass;
            if ((uint)p >= (uint)m_PassMax.Length || !(ms >= 0.0))
                return;
            m_PassCount[p]++;
            if (ms > m_PassMax[p])
                m_PassMax[p] = ms;
        }

        /// <summary>One rendered frame: our ms, the whole frame's ms, the sim speed bucket (SpeedBucket). True when the frame is the window's
        /// new worst (the caller stamps its game time, StampWorst).</summary>
        public bool AddFrame(double modMs, double frameMs, int speedBucket)
        {
            if (!(modMs >= 0.0))
                modMs = 0.0;
            if (!(frameMs >= 0.0))
                frameMs = 0.0;
            Frames++;
            ModSumMs += modMs;
            if (modMs > ModMaxMs)
                ModMaxMs = modMs;
            m_Hist[BucketOf(modMs)]++;
            FrameSumMs += frameMs;
            m_SpeedFrames[speedBucket < 0 ? 0 : speedBucket > 3 ? 3 : speedBucket]++;
            if (frameMs > HitchMs)
            {
                Hitches++;
                if (speedBucket <= 0)
                    HitchesPaused++;
            }
            if (frameMs <= WorstFrameMs)
                return false;
            WorstFrameMs = frameMs;
            WorstPaused = speedBucket <= 0;
            return true;
        }

        /// <summary>The game time of the worst frame: a SkiMoneyRules month key and a minute of the day (-1 = unknown).</summary>
        public void StampWorst(int monthKey, int minute)
        {
            WorstMonthKey = monthKey;
            WorstMinute = minute;
        }

        /// <summary>0 paused, 1, 2, 3 = the sim speed (SimulationSystem.selectedSpeed: 0, 1, 2, 3 and up).</summary>
        public static int SpeedBucket(float selectedSpeed) =>
            !(selectedSpeed > 0f) ? 0 : selectedSpeed <= 1.5f ? 1 : selectedSpeed <= 2.5f ? 2 : 3;

        public static int BucketOf(double ms)
        {
            if (!(ms > 0.0))
                return 0;
            if (ms < 2.0)
                return Math.Min(FineBuckets - 1, (int)(ms / 0.01));
            if (ms < 20.0)
                return FineBuckets + Math.Min(MidBuckets - 1, (int)((ms - 2.0) / 0.1));
            if (ms < 200.0)
                return FineBuckets + MidBuckets + Math.Min(CoarseBuckets - 1, (int)(ms - 20.0));
            return Buckets - 1;
        }

        /// <summary>The upper edge of a bucket in ms (the overflow bucket: +infinity).</summary>
        public static double BucketUpperMs(int b)
        {
            if (b < FineBuckets)
                return (b + 1) * 0.01;
            if (b < FineBuckets + MidBuckets)
                return 2.0 + (b - FineBuckets + 1) * 0.1;
            if (b < Buckets - 1)
                return 20.0 + (b - FineBuckets - MidBuckets + 1);
            return double.PositiveInfinity;
        }

        /// <summary>The 99th percentile of our ms per frame: the upper edge of the bucket that holds it, never above the window's max. 0 with
        /// no frame.</summary>
        public double P99Ms()
        {
            if (Frames == 0)
                return 0.0;
            long need = (long)Math.Ceiling(Frames * 0.99);
            long cum = 0;
            for (int b = 0; b < Buckets; b++)
            {
                cum += m_Hist[b];
                if (cum >= need)
                    return Math.Min(BucketUpperMs(b), ModMaxMs);
            }
            return ModMaxMs;
        }

        /// <summary>The line (one line, plain English, invariant culture). <paramref name="seconds"/> is the window's real length;
        /// <paramref name="why"/> is null for a full window, else the reason of a partial one ("the city was left").</summary>
        public string Format(double seconds, PerfCounts c, string why)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(640);
            sb.Append("Perf [self-report] ").Append(seconds.ToString("F0", inv)).Append(" s");
            if (why != null)
                sb.Append(" (partial: ").Append(why).Append(')');
            double meanFrame = Frames > 0 ? FrameSumMs / Frames : 0.0;
            double meanMod = Frames > 0 ? ModSumMs / Frames : 0.0;
            sb.Append(", ").Append(Frames.ToString("N0", inv)).Append(" frames, mean frame ").Append(meanFrame.ToString("F2", inv)).Append(" ms (")
              .Append((meanFrame > 0.0 ? 1000.0 / meanFrame : 0.0).ToString("F1", inv)).Append(" fps)");
            sb.Append(". The mod's main thread: ").Append(meanMod.ToString("F2", inv)).Append(" ms per frame = ")
              .Append((meanFrame > 0.0 ? meanMod / meanFrame * 100.0 : 0.0).ToString("F1", inv)).Append(" % of the frame (p99 ")
              .Append(P99Ms().ToString("F2", inv)).Append(" ms, max ").Append(ModMaxMs.ToString("F2", inv)).Append(" ms; ")
              .Append(m_NameCount).Append(" systems timed)");

            sb.Append(". Most per frame:");
            AppendTopSystems(sb, byMax: false, inv);
            sb.Append(". Slowest single updates:");
            AppendTopSystems(sb, byMax: true, inv);
            if (m_Stopped > 0)
                sb.Append(". Updates with a garbage collection in them: ").Append(m_Stopped).Append(", the longest ").Append(m_Names[m_StoppedSlot]).Append(' ')
                  .Append(SkiPerfMeter.TicksMs(m_StoppedTicks).ToString("F2", inv)).Append(" ms");
            sb.Append(". Periodic passes by max:");
            AppendTopPasses(sb, inv);

            sb.Append(". Worst frame (the whole game) ").Append(WorstFrameMs.ToString("F1", inv)).Append(" ms at ")
              .Append(GameTimeText(WorstMonthKey, WorstMinute)).Append(" game time").Append(WorstPaused ? " (paused)" : "")
              .Append("; frames over ").Append(HitchMs.ToString("F0", inv)).Append(" ms: ").Append(Hitches).Append(" (").Append(HitchesPaused).Append(" paused)");
            sb.Append(". Speed: paused ").Append(Percent(m_SpeedFrames[0], inv)).Append(", 1x ").Append(Percent(m_SpeedFrames[1], inv))
              .Append(", 2x ").Append(Percent(m_SpeedFrames[2], inv)).Append(", 3x ").Append(Percent(m_SpeedFrames[3], inv));
            sb.Append(". Entities ").Append(c.Entities.ToString("N0", inv)).Append("; ours: ")
              .Append(c.Signs).Append(" sign(s), ").Append(c.Runs).Append(" run(s), ").Append(c.Trails).Append(" trail(s), ")
              .Append(c.Lifts).Append(" lift(s), ").Append(c.Chairs).Append(" chair(s), ").Append(c.Riders).Append(" rider(s)");
            sb.Append(". Garbage collections: gen0 ").Append(c.Gen0).Append(", gen1 ").Append(c.Gen1).Append(", gen2 ").Append(c.Gen2);
            if (c.HeapStartMb > 0.0 && c.HeapEndMb > 0.0)
                sb.Append(" (managed heap ").Append(c.HeapStartMb.ToString("F1", inv)).Append(" -> ").Append(c.HeapEndMb.ToString("F1", inv)).Append(" MB)");
            sb.Append(". Burst ").Append(c.BurstOn ? "on" : "OFF (managed jobs)").Append('.');
            return sb.ToString();
        }

        private string Percent(int frames, CultureInfo inv) =>
            (Frames > 0 ? frames * 100.0 / Frames : 0.0).ToString("F0", inv) + " %";

        /// <summary>The 3 systems with the largest total (shown as ms per frame) or the largest single update. No allocation: three passes
        /// over the slots.</summary>
        private void AppendTopSystems(StringBuilder sb, bool byMax, CultureInfo inv)
        {
            long[] values = byMax ? m_SysMaxTicks : m_SysTicks;
            int last = -1;
            long lastValue = long.MaxValue;
            int shown = 0;
            for (int k = 0; k < 3; k++)
            {
                int best = -1;
                long bestValue = 0;
                for (int i = 0; i < m_NameCount; i++)
                {
                    long v = values[i];
                    // strictly below the last shown, or equal with a higher slot (ties keep slot order)
                    bool after = v < lastValue || (v == lastValue && i > last);
                    if (after && v > 0 && (best < 0 || v > bestValue))
                    {
                        best = i;
                        bestValue = v;
                    }
                }
                if (best < 0)
                    break;
                double ms = SkiPerfMeter.TicksMs(bestValue);
                if (!byMax)
                    ms = Frames > 0 ? ms / Frames : 0.0;
                sb.Append(shown++ == 0 ? " " : ", ").Append(m_Names[best]).Append(' ').Append(ms.ToString("F2", inv));
                last = best;
                lastValue = bestValue;
            }
            sb.Append(shown == 0 ? " none" : " ms");
        }

        private void AppendTopPasses(StringBuilder sb, CultureInfo inv)
        {
            int last = -1;
            double lastValue = double.MaxValue;
            int shown = 0;
            for (int k = 0; k < 3; k++)
            {
                int best = -1;
                double bestValue = 0.0;
                for (int i = 0; i < m_PassMax.Length; i++)
                {
                    if (m_PassCount[i] == 0)
                        continue;
                    double v = m_PassMax[i];
                    bool after = v < lastValue || (v == lastValue && i > last);
                    if (after && (best < 0 || v > bestValue))
                    {
                        best = i;
                        bestValue = v;
                    }
                }
                if (best < 0)
                    break;
                sb.Append(shown++ == 0 ? " " : ", ").Append(PassName((PerfPass)best)).Append(' ').Append(bestValue.ToString("F2", inv))
                  .Append(" ms (").Append(m_PassCount[best]).Append("x)");
                last = best;
                lastValue = bestValue;
            }
            if (shown == 0)
                sb.Append(" none ran");
        }

        public static string PassName(PerfPass pass)
        {
            switch (pass)
            {
                case PerfPass.CensusBuild: return "lift census build";
                case PerfPass.ChairRebuild: return "chair loop rebuild";
                case PerfPass.TramRebuild: return "tram rebuild";
                case PerfPass.OwnershipSweep: return "run ownership sweep";
                case PerfPass.AttractivenessRecompute: return "attractiveness recompute";
                case PerfPass.SkierGraph: return "skier graph build";
                case PerfPass.PassSaleSlice: return "season pass sale slice";
                default: return "pass " + ((int)pass).ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>"2027-01 13:42" from a SkiMoneyRules month key (year x 12 + month index) and a minute of the day; "unknown" when either
        /// is negative.</summary>
        public static string GameTimeText(int monthKey, int minute)
        {
            if (monthKey < 0 || minute < 0)
                return "unknown";
            CultureInfo inv = CultureInfo.InvariantCulture;
            return (monthKey / 12).ToString(inv) + "-" + (monthKey % 12 + 1).ToString("D2", inv) + " " +
                   (minute / 60).ToString("D2", inv) + ":" + (minute % 60).ToString("D2", inv);
        }
    }
}
