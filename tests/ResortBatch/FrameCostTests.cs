// The cost lines' pure clauses (SkiFrameCost.Ms.cs: the collector clause, the skier spines split), the snow-line grid built over several
// frames (SnowLineRules.SampleRows), and the skier graph's log lines kept out of the timed region.

using System;
using System.IO;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class FrameCostTests
    {
        /// <summary>A smooth hill with a ridge: a contour at most levels, saddles included.</summary>
        private struct Hill : SnowLineRules.IHeightAt
        {
            public float At(float x, float z) => 500f + 0.05f * x - 0.03f * z + 40f * (float)Math.Sin(x * 0.004) * (float)Math.Cos(z * 0.003);
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            const string G1 = "GC-1";
            check(SkiGcProbe.Text(0, -1, -1) == "0 garbage collection(s)", G1, "without the heap: the count alone");
            string grew = SkiGcProbe.Text(2, 100L * 1048576, 101L * 1048576);
            check(grew == "2 garbage collection(s), managed heap 100.0 -> 101.0 MB", G1, $"the heap clause: {grew}");
            string shrank = SkiGcProbe.Text(0, 300L * 1048576, 200L * 1048576);
            check(shrank.EndsWith("(it shrank: the collector freed memory)", StringComparison.Ordinal), G1,
                  $"a heap that shrank names a collection the count missed: {shrank}");
            string live = SkiGcProbe.Begin(true).Text();
            check(live.Contains(" garbage collection(s), managed heap ") && !SkiGcProbe.Begin(false).Text().Contains("heap"), G1,
                  $"a live probe writes the heap clause only when asked: {live}");

            const string G2 = "GC-2";
            var split = new SkiSpineSplit { SyncMs = 0.5, RunBuildMs = 0.1, RepackMs = 0.2, GraphMs = 11.0, GeometryMs = 0.34, OpenMs = 0.75, FeedMs = 0.01 };
            string text = split.Text();
            check(text == "spines: sync 0.50 (run build 0.10, repack 0.20, the rest 0.20), graph 11.00 (geometry 0.34, open pass 0.75, the rest 9.91), " +
                          "lift feed 0.01 ms", G2, $"the split names the part no sub-timer covers: {text}");
            split.Clear();
            check(split.Text().Contains("graph 0.00 (geometry 0.00, open pass 0.00, the rest 0.00)"), G2, "Clear zeroes every part");

            // SL-STAGE: the grid sampled BuildRowsPerFrame rows a frame equals one pass bit for bit, and so do both contours.
            const string S = "SL-STAGE";
            int side = SnowLineRules.GridSide;
            float cell = SnowLineRules.CellM;
            check(SnowLineRules.BuildRowsPerFrame * SnowLineRules.BuildFrames >= side && SnowLineRules.BuildFrames >= 2 &&
                  SnowLineRules.BuildRowsPerFrame * (SnowLineRules.BuildFrames - 1) < side, S,
                  $"{SnowLineRules.BuildFrames} frames of {SnowLineRules.BuildRowsPerFrame} rows cover {side} rows, every frame has rows");
            float ox = SnowLineRules.Origin(1234.5f, side, cell), oz = SnowLineRules.Origin(-987.25f, side, cell);
            var hill = new Hill();
            var once = new float[side * side];
            SnowLineRules.SampleRows(once, side, ox, oz, cell, 0, side, ref hill);
            var staged = new float[side * side];
            for (int k = 0; k < staged.Length; k++)
                staged[k] = float.NaN;   // a row the steps miss stays NaN
            int frames = 0;
            for (int row = 0; row < side; row += SnowLineRules.BuildRowsPerFrame)
            {
                SnowLineRules.SampleRows(staged, side, ox, oz, cell, row, Math.Min(side, row + SnowLineRules.BuildRowsPerFrame), ref hill);
                frames++;
            }
            int differ = 0;
            for (int k = 0; k < once.Length; k++)
                if (BitConverter.SingleToInt32Bits(once[k]) != BitConverter.SingleToInt32Bits(staged[k]))
                    differ++;
            check(frames == SnowLineRules.BuildFrames && differ == 0, S, $"{frames} staged steps, {differ} sample(s) differ from one pass");
            bool sameLines = true;
            int segments = 0;
            foreach (float level in new[] { 480f, 500f, 515.5f, 530f })
            {
                var a = new SnowLineRules.Segment[SnowLineRules.MaxSegmentsPerContour];
                var b = new SnowLineRules.Segment[SnowLineRules.MaxSegmentsPerContour];
                int na = SnowLineRules.MarchingSquares(once, side, ox, oz, cell, level, a);
                int nb = SnowLineRules.MarchingSquares(staged, side, ox, oz, cell, level, b);
                segments += na;
                sameLines &= na == nb;
                for (int k = 0; k < na && sameLines; k++)
                    sameLines &= a[k].AX.Equals(b[k].AX) && a[k].AZ.Equals(b[k].AZ) && a[k].BX.Equals(b[k].BX) && a[k].BZ.Equals(b[k].BZ);
            }
            check(sameLines && segments > 0, S, $"the contours of the staged grid equal one pass's ({segments} segment(s) over 4 levels)");

            // The skier graph's lines are owed to the frame and written after its timer (a log write in the spines section is a stall the
            // spike line cannot name).
            const string L = "LOG-RG";
            string graph = CatalogGuardTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Graph.cs");
            string carrier = CatalogGuardTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.cs");
            if (!check(graph != null && carrier != null, L, "SkiCarrierSystem.cs and SkiCarrierSystem.Graph.cs found"))
                return;
            string g = File.ReadAllText(graph), c = File.ReadAllText(carrier);
            string update = Slice(g, "private void UpdateGraph()", "private void CollectLifts("), log = Slice(g, "private void LogGraph()", "public byte EndOf(");
            check(update != null && log != null && !update.Contains("Mod.Log.") && !log.Contains("Mod.Log.") &&
                  update.Contains("LogAfterFrame(") && log.Contains("LogAfterFrame("), L,
                  "UpdateGraph and LogGraph write no log line in the timed region (LogAfterFrame)");
            check(c.Contains("LogAfterFrame($\"Skiers [spine]:") && c.Contains("m_Sections.Detail = m_SpineSplit.Text;"), L,
                  "the spine failure line is owed to the frame and the spike line carries the spines split");
        }

        /// <summary>The text from <paramref name="from"/> to the next <paramref name="to"/>, null when either is missing.</summary>
        private static string Slice(string text, string from, string to)
        {
            int a = text.IndexOf(from, StringComparison.Ordinal);
            int b = a >= 0 ? text.IndexOf(to, a, StringComparison.Ordinal) : -1;
            return b > a ? text.Substring(a, b - a) : null;
        }
    }
}
