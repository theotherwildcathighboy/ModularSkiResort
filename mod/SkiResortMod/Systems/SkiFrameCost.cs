// SkiFrameCost: per-section main-thread timing of one system's OnUpdate, for the "[cost] spike" line and the bridge reads
// ("skier read", "rider read": "sections"). A frame whose total is at or over SpikeMs writes one line that names every section and the
// wait points inside them (SkiWaitProbe), so the game pins the hot path. The line prints only with Options > Diagnostics > Measurement
// diagnostics on; the section maxima (since the load) are always kept (a Stopwatch tick per section, no allocation).
using System;
using System.Diagnostics;
using System.Text;

namespace SkiResortMod.Systems
{
    /// <summary>Which walk-lane search ran (SkiRiderSystem.AddLanesAround): a host's station lanes, the 100 m lanes around a release
    /// with none, one ring of the base ladder, the 2 m check of a kept pick.</summary>
    internal enum LaneSearchKind : byte { Station = 0, Near = 1, BaseRing = 2, Check = 3, Count = 4 }

    /// <summary>Wait points inside the sections, summed over one frame of the system that resets them (both custody systems run on the main
    /// thread one after the other, each resets at its own start). Times are main-thread ms.</summary>
    internal static class SkiWaitProbe
    {
        /// <summary>Search-tree dependency waits (net + static trees of the walk-lane search, the moving tree of a boarding).</summary>
        public static double TreeWaitMs;
        public static int TreeWaits;
        /// <summary>Walk-lane searches (AddLanesAround: the tree waits, the iteration and the lane filter) and their count.</summary>
        public static double LaneSearchMs;
        public static int LaneSearches;
        /// <summary>The searches by LaneSearchKind.</summary>
        public static readonly int[] LaneSearchByKind = new int[(int)LaneSearchKind.Count];
        /// <summary>ReleaseRider in full (spot pick included) and the count.</summary>
        public static double ReleaseMs;
        public static int Releases;
        /// <summary>ReleaseRider's EntityManager writes (structural changes complete every tracked job).</summary>
        public static double StructMs;
        /// <summary>ReleaseRider's first structural change alone (the one that completes the tracked jobs, when any are running).</summary>
        public static double FirstWriteMs;
        /// <summary>ReleaseRider's Compose (main-thread Transform reads: they complete the jobs that write Transform).</summary>
        public static double ComposeMs;
        /// <summary>SkiCarrierSystem.HandleEvents: the bottom decisions (Decide) and the finishes (Finish: a line or a release).</summary>
        public static double DecideMs, FinishMs;
        public static int Decides, Finishes;
        /// <summary>Boot walk route builds (SkiCarrierSystem.RouteOf: the obstacle and road collection, the water wait, the detour
        /// search), their count, and the asks a frame's build budget sent to a later frame (BootWalkRules.RouteBuildsPerFrame).</summary>
        public static double RouteMs;
        public static int Routes, RoutesDeferred;
        /// <summary>The route time split: build steps run (BootWalkRules.RouteStepMs each at most), the collection (door, obstacles,
        /// roads), the waits inside it (the static tree, the component writers, the water surface), the plan steps.</summary>
        public static double RouteCollectMs, RouteWaitMs, RoutePlanMs;
        public static int RouteSteps;
        /// <summary>The boot walk start hook (SkiCarrierSystem.StartBootWalk, called from the rider system's line pass): its whole time
        /// (route, carrier and gear creation: structural changes), its asks, the walks started, and its wait on the carrier system's job.</summary>
        public static double WalkStartMs, CarrierJobWaitMs;
        public static int WalkStartAsks, WalkStarts;
        /// <summary>The intercept pass (SkiRiderSystem.Intercept) in this frame: the candidates judged, the solo takes (TakeSolo) and
        /// the family takes (InterceptGroup) with their time and the slowest one, Board's writes inside them, and a pass carried to the
        /// next frame (SkiLiftDayRules.InterceptGoesOn: 1 when the frame's budget stopped it).</summary>
        public static double InterceptSoloMs, InterceptSoloMaxMs, InterceptGroupMs, InterceptGroupMaxMs, BoardMs;
        public static int InterceptCandidates, InterceptSolos, InterceptGroups, Boards, InterceptCarried;
        /// <summary>The proximity pass split (a proximity spike named no wait point before). Its first main-thread Transform read
        /// completes every job that writes Transform (the chair mover among them), then the boarding checks (BoardFrom) and the unloads
        /// at a base or a top (UnloadAtBase, UnloadAtTop: a lap, a lunch, a hand-off or a release).</summary>
        public static double ProximityWaitMs, ProximityBoardMs, ProximityUnloadMs;
        public static int ProximityBoards, ProximityUnloads;
        /// <summary>The rider day section split (SkiRiderSystem.DayUpdate): the close requests with the carrier count, then the line pass
        /// (DayPasses): its lunch pass, its line riders, the families going home with the line relays, the line layouts (DayLayouts, the
        /// anchor pose reads inside them: a Transform read completes the jobs that write Transform) and the hourly line.</summary>
        public static double DayCloseMs, DayLunchMs, DayRidersMs, DayPartyMs, DayLayoutMs, DayPoseMs, DayLogMs;
        public static int DayPasses, DayLayouts;
        /// <summary>The riders hidden or shown (Unspawned added or removed: structural writes that complete the running jobs), their time,
        /// and the first one's alone.</summary>
        public static double VisMs, VisFirstMs;
        public static int Vis;

        public static void Reset()
        {
            TreeWaitMs = LaneSearchMs = ReleaseMs = StructMs = FirstWriteMs = ComposeMs = DecideMs = FinishMs = RouteMs = WalkStartMs = CarrierJobWaitMs = 0.0;
            RouteCollectMs = RouteWaitMs = RoutePlanMs = 0.0;
            InterceptSoloMs = InterceptSoloMaxMs = InterceptGroupMs = InterceptGroupMaxMs = BoardMs = 0.0;
            InterceptCandidates = InterceptSolos = InterceptGroups = Boards = InterceptCarried = 0;
            ProximityWaitMs = ProximityBoardMs = ProximityUnloadMs = 0.0;
            ProximityBoards = ProximityUnloads = 0;
            DayCloseMs = DayLunchMs = DayRidersMs = DayPartyMs = DayLayoutMs = DayPoseMs = DayLogMs = VisMs = VisFirstMs = 0.0;
            DayPasses = DayLayouts = Vis = 0;
            TreeWaits = LaneSearches = Releases = Decides = Finishes = Routes = RoutesDeferred = WalkStartAsks = WalkStarts = RouteSteps = 0;
            Array.Clear(LaneSearchByKind, 0, LaneSearchByKind.Length);
        }

        /// <summary>The wait points of the frame, each group only when it counted anything ("no wait point" when none did).</summary>
        public static string Text()
        {
            var sb = new StringBuilder(256);
            void Group(bool any, string text)
            {
                if (any)
                    sb.Append(sb.Length > 0 ? ", " : "").Append(text);
            }
            Group(Decides > 0, FormattableString.Invariant($"decides {Decides} ({DecideMs:F2} ms)"));
            Group(Finishes > 0, FormattableString.Invariant($"finishes {Finishes} ({FinishMs:F2} ms)"));
            Group(Releases > 0, FormattableString.Invariant($"releases {Releases} ({ReleaseMs:F2} ms: compose {ComposeMs:F2}, writes {StructMs:F2}, first write {FirstWriteMs:F2})"));
            Group(LaneSearches > 0, FormattableString.Invariant($"lane searches {LaneSearches} ({LaneSearchMs:F2} ms), of them station {LaneSearchByKind[(int)LaneSearchKind.Station]}, ") +
                  FormattableString.Invariant($"near {LaneSearchByKind[(int)LaneSearchKind.Near]}, base ring {LaneSearchByKind[(int)LaneSearchKind.BaseRing]}, ") +
                  FormattableString.Invariant($"check {LaneSearchByKind[(int)LaneSearchKind.Check]}"));
            Group(TreeWaits > 0, FormattableString.Invariant($"tree waits {TreeWaits} ({TreeWaitMs:F2} ms)"));
            Group(Routes > 0 || RoutesDeferred > 0 || RouteSteps > 0,
                  FormattableString.Invariant($"boot routes built {Routes} ({RouteMs:F2} ms, {RoutesDeferred} asks left to a later frame) in {RouteSteps} build step(s) ") +
                  FormattableString.Invariant($"(collect {RouteCollectMs:F2} ms with waits {RouteWaitMs:F2} ms, plan {RoutePlanMs:F2} ms)"));
            Group(WalkStartAsks > 0, FormattableString.Invariant($"boot walk starts {WalkStarts} of {WalkStartAsks} asks ({WalkStartMs:F2} ms, of it the carrier job wait {CarrierJobWaitMs:F2} ms)"));
            Group(InterceptCandidates > 0 || InterceptSolos > 0 || InterceptGroups > 0 || Boards > 0 || InterceptCarried > 0,
                  FormattableString.Invariant($"intercept {InterceptCandidates} candidate(s): {InterceptSolos} solo take(s) ({InterceptSoloMs:F2} ms, slowest {InterceptSoloMaxMs:F2}), ") +
                  FormattableString.Invariant($"{InterceptGroups} family take(s) ({InterceptGroupMs:F2} ms, slowest {InterceptGroupMaxMs:F2}), boardings {Boards} ({BoardMs:F2} ms), ") +
                  (InterceptCarried > 0 ? "the rest carried to the next frame" : "none carried"));
            Group(ProximityWaitMs >= 0.5 || ProximityBoardMs >= 0.5 || ProximityUnloadMs >= 0.5,
                  FormattableString.Invariant($"proximity: Transform job wait {ProximityWaitMs:F2} ms, {ProximityBoards} boarding check(s) ({ProximityBoardMs:F2} ms), ") +
                  FormattableString.Invariant($"{ProximityUnloads} unload(s) ({ProximityUnloadMs:F2} ms)"));
            double day = DayCloseMs + DayLunchMs + DayRidersMs + DayPartyMs + DayLayoutMs + DayLogMs;
            Group(day >= 0.5,
                  FormattableString.Invariant($"day: close + count {DayCloseMs:F2} ms, {DayPasses} line pass(es): lunch {DayLunchMs:F2}, line riders {DayRidersMs:F2}, ") +
                  FormattableString.Invariant($"families + relays {DayPartyMs:F2}, {DayLayouts} layout(s) {DayLayoutMs:F2} (anchor pose reads {DayPoseMs:F2}), hourly line {DayLogMs:F2}"));
            Group(Vis > 0, FormattableString.Invariant($"hides / shows {Vis} ({VisMs:F2} ms, the first {VisFirstMs:F2})"));
            return sb.Length > 0 ? sb.ToString() : "no wait point";
        }
    }

    internal sealed partial class SkiFrameCost
    {
        /// <summary>A frame at or over this total writes the spike line (Measurement diagnostics on).</summary>
        public const double SpikeMs = 3.0;
        /// <summary>At most this many spike lines per load, then one per SpikeLogEvery spikes.</summary>
        private const int SpikeLinesPerLoad = 300, SpikeLogEvery = 50;

        private readonly string m_Prefix;
        private readonly string[] m_Names;
        private readonly double[] m_Frame, m_Max;
        private long m_Last;
        private int m_Spikes;
        private double m_Probe, m_ProbeMax;   // SkiWaitProbe.TreeWaitMs of the frame, the largest seen
        private SkiGcProbe m_Gc;   // the collector at the frame's start: a collection inside the frame stalls whatever section runs

        /// <summary>The system's own split of a section, appended to the spike line (null = none). Called only for a spike line.</summary>
        public Func<string> Detail;

        public SkiFrameCost(string prefix, params string[] names)
        {
            m_Prefix = prefix;
            m_Names = names;
            m_Frame = new double[names.Length];
            m_Max = new double[names.Length];
        }

        public void Reset()
        {
            Array.Clear(m_Frame, 0, m_Frame.Length);
            Array.Clear(m_Max, 0, m_Max.Length);
            m_Spikes = 0;
            m_ProbeMax = 0.0;
        }

        /// <summary>The frame starts: sections zero, the wait probe resets.</summary>
        public void Start()
        {
            Array.Clear(m_Frame, 0, m_Frame.Length);
            SkiWaitProbe.Reset();
            m_Gc = SkiGcProbe.Begin(SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn);
            m_Last = Stopwatch.GetTimestamp();
        }

        /// <summary>The time since the last Start / Lap goes to <paramref name="section"/>.</summary>
        public void Lap(int section)
        {
            long now = Stopwatch.GetTimestamp();
            m_Frame[section] += TicksMs(now - m_Last);
            m_Last = now;
        }

        /// <summary>The frame ends with <paramref name="totalMs"/> (the system's own cost sample): maxima, and the spike line.</summary>
        public void End(double totalMs, uint frame)
        {
            for (int i = 0; i < m_Frame.Length; i++)
                if (m_Frame[i] > m_Max[i])
                    m_Max[i] = m_Frame[i];
            m_Probe = SkiWaitProbe.TreeWaitMs;
            if (m_Probe > m_ProbeMax)
                m_ProbeMax = m_Probe;
            if (totalMs < SpikeMs || !SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                return;
            m_Spikes++;
            if (m_Spikes > SpikeLinesPerLoad && m_Spikes % SpikeLogEvery != 0)
                return;
            var sb = new StringBuilder(256);
            sb.Append(m_Prefix).Append(" [cost] spike ").Append(totalMs.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(" ms:");
            for (int i = 0; i < m_Names.Length; i++)
                sb.Append(' ').Append(m_Names[i]).Append(' ').Append(m_Frame[i].ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(i < m_Names.Length - 1 ? "," : ";");
            sb.Append(' ').Append(SkiWaitProbe.Text());
            string detail = Detail?.Invoke();
            if (!string.IsNullOrEmpty(detail))
                sb.Append("; ").Append(detail);
            sb.Append("; ").Append(m_Gc.Text());
            sb.Append("; spike ").Append(m_Spikes).Append(" at frame ").Append(frame);
            Mod.Log.Info(sb.ToString());
        }

        /// <summary>This frame's time in <paramref name="section"/>, ms (valid until the next Start).</summary>
        public double FrameMs(int section) => m_Frame[section];

        /// <summary>"pose 0.02, tags 0.01 ms": each section's largest frame since the load.</summary>
        public string MaximaText()
        {
            var sb = new StringBuilder(128);
            for (int i = 0; i < m_Names.Length; i++)
                sb.Append(i > 0 ? ", " : "").Append(m_Names[i]).Append(' ').Append(m_Max[i].ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            return sb.Append(" ms").ToString();
        }

        /// <summary>JSON members (no braces): "sections":{name: max ms since the load}, "treeWaitMax".</summary>
        public string Json()
        {
            var sb = new StringBuilder(160);
            sb.Append("\"sections\":{");
            for (int i = 0; i < m_Names.Length; i++)
                sb.Append(i > 0 ? "," : "").Append('"').Append(m_Names[i]).Append("\":").Append(m_Max[i].ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append("},\"treeWaitMax\":").Append(m_ProbeMax.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
              .Append(",\"spikes\":").Append(m_Spikes);
            return sb.ToString();
        }
    }

    /// <summary>The last samples of a system's frame cost (ms) and their percentiles, for the bridge reads (costP50, costP95, costMax,
    /// costSamples). The two custody systems kept the same ring and the same percentile pick.</summary>
    internal sealed class SkiCostRing
    {
        private readonly double[] m_Ms;
        private int m_Next;

        public SkiCostRing(int capacity)
        {
            m_Ms = new double[capacity];
        }

        /// <summary>Samples held (at most the capacity).</summary>
        public int Count { get; private set; }

        public void Reset() => Count = m_Next = 0;

        public void Add(double ms)
        {
            m_Ms[m_Next] = ms;
            m_Next = (m_Next + 1) % m_Ms.Length;
            if (Count < m_Ms.Length)
                Count++;
        }

        /// <summary>The median, the 95th percentile (index min(n - 1, (int)(n * 0.95)) of the sorted samples) and the largest; 0 with no
        /// sample.</summary>
        public void Percentiles(out double p50, out double p95, out double max)
        {
            int n = Count;
            if (n == 0)
            {
                p50 = p95 = max = 0;
                return;
            }
            var s = new double[n];
            Array.Copy(m_Ms, s, n);
            Array.Sort(s);
            p50 = s[n / 2];
            p95 = s[Math.Min(n - 1, (int)(n * 0.95))];
            max = s[n - 1];
        }
    }
}
