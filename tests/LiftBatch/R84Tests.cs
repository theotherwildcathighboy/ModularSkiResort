// r84 (the r82 check: the noon load's "Skiers [cost]" frame 38.40 ms = spines 9.79 (7.07 ms of it the lift tops) + adopt 28.58 for 125
// skiers; every load 9.8-13.5 ms of spines; the first intercept 9.7 ms of non-route "day"; proximity 9.85 ms at the first top handoff).
// - SN84-1 SpineNearest.NearestArc equals SkiCarrierRules.NearestArc bit for bit (arc and distance): 4000 random packed spines (2 m pack,
//          random bends, 20-2600 m) x points on the spine, beside it, far away and at a lift top
// - SN84-2 Beyond is never true where the full scan finds a point within the radius, and it is true for far tops
// - SN84-3 the edges: no bounds (short or empty spine) = the original; bounds of another spine length = the original
// - SN84-4 the measurement: a Corwen-like layout (11 spines 105-2198 m, 5 lift tops, 125 skiers on their runs): the lift tops (StartsAtTop)
//          and the adoption reads, the full scan against the pruned one (host .NET 8; Mono in game is slower by a similar factor)
// - AD84-1..3 the adoption's step rules (AdoptHolds, AdoptStepGoesOn) and the gear archetype's type swap (SwapTypes)
// - SRC84 the wiring: SkiCarrierSystem (bounds built with the spine, every nearest-arc read pruned, the early out in StartsAtTop, the
//          adoption hold and steps, the line after the timer, the gear archetype), the warm walks (PlayWarm, DayWarm: every root declared,
//          started at the Game-mode preload, noted at first use) and the Riders "intercept" section
// Where-tags `spine/SN84-*`, `adopt/AD84-*`, `r84/SRC84`.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class R84Tests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;
        private const string Dir = "mod/SkiResortMod/Systems";

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Exact();
            Edges();
            Measure();
            AdoptRules();
            Sources();
            s_Check = null;
        }

        /// <summary>A packed spine like SkiCarrierSystem.AddSpine's: a bent polyline of about <paramref name="lengthM"/> at (ox, oz).</summary>
        private static UniformSpine Spine(ref Unity.Mathematics.Random r, float lengthM, float2 origin)
        {
            int n = math.max(2, (int)(lengthM / 25f) + 1);
            var pts = new float2[n];
            var w = new float[n];
            float heading = r.NextFloat(0f, 2f * math.PI);
            float2 p = origin;
            for (int i = 0; i < n; i++)
            {
                pts[i] = p;
                w[i] = r.NextFloat(12f, 60f);
                heading += r.NextFloat(-0.5f, 0.5f);
                p += new float2(math.cos(heading), math.sin(heading)) * (lengthM / math.max(1, n - 1));
            }
            var poly = new PolylineSpine(pts, w);
            return UniformSpine.Of(ref poly);
        }

        private static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

        private static void Exact()
        {
            var r = new Unity.Mathematics.Random(0x84A5u);
            int spines = 0, reads = 0, diff = 0, beyondWrong = 0, beyondTrue = 0;
            string first = null;
            for (int k = 0; k < 4000; k++)
            {
                float len = k < 40 ? r.NextFloat(4f, 20f) : r.NextFloat(20f, 2600f);
                float2 origin = new float2(r.NextFloat(-7000f, 7000f), r.NextFloat(-7000f, 7000f));
                UniformSpine u = Spine(ref r, len, origin);
                if (u.Pos == null || u.Pos.Length < 2)
                    continue;
                spines++;
                SpineBounds b = SpineNearest.Bounds(ref u);
                for (int q = 0; q < 12; q++)
                {
                    float2 point;
                    int kind = q % 4;
                    float s0 = r.NextFloat(0f, u.LengthM);
                    u.Sample(s0, out float2 on, out float2 tan, out _);
                    if (kind == 0)
                        point = on;                                                        // a skier on its line
                    else if (kind == 1)
                        point = on + new float2(tan.y, -tan.x) * r.NextFloat(-40f, 40f);   // beside it
                    else if (kind == 2)
                        point = on + r.NextFloat2Direction() * r.NextFloat(60f, 400f);     // a lift top near or not
                    else
                        point = origin + r.NextFloat2Direction() * r.NextFloat(500f, 5000f);   // far away
                    float sa = SkiCarrierRules.NearestArc(ref u, point, out float da);
                    float sb = SpineNearest.NearestArc(ref u, b, point, out float db);
                    reads++;
                    if (!Same(sa, sb) || !Same(da, db))
                    {
                        diff++;
                        first = first ?? FormattableString.Invariant($"spine {k} ({u.LengthM:F1} m) point {point}: full {sa}/{da}, pruned {sb}/{db}");
                    }
                    bool beyond = SpineNearest.Beyond(b, point, SkiCarrierRules.GlideMaxM);
                    if (beyond)
                    {
                        beyondTrue++;
                        if (!(da > SkiCarrierRules.GlideMaxM))
                            beyondWrong++;
                    }
                }
            }
            Check(spines > 3500 && diff == 0, "spine/SN84-1",
                  $"the pruned nearest arc equals the full scan bit for bit: {reads} reads on {spines} spines, {diff} differ{(first != null ? "; first: " + first : "")}");
            Check(beyondWrong == 0 && beyondTrue > reads / 8, "spine/SN84-2",
                  $"Beyond (GlideMaxM) is true only where the full scan is over the radius: {beyondTrue} true, {beyondWrong} wrong");
        }

        private static void Edges()
        {
            var empty = new UniformSpine(null, null, null, 2f);
            var one = new UniformSpine(new[] { new float2(5f, 5f) }, new[] { new float2(0f, 1f) }, new[] { 10f }, 2f);
            bool nulls = SpineNearest.Bounds(ref empty) == null && SpineNearest.Bounds(ref one) == null;
            float sa = SkiCarrierRules.NearestArc(ref one, new float2(9f, 1f), out float da);
            float sb = SpineNearest.NearestArc(ref one, null, new float2(9f, 1f), out float db);
            var r = new Unity.Mathematics.Random(7u);
            UniformSpine a = Spine(ref r, 400f, float2.zero), c = Spine(ref r, 900f, float2.zero);
            SpineBounds wrong = SpineNearest.Bounds(ref c);   // another spine's bounds: the length check falls back
            float s1 = SkiCarrierRules.NearestArc(ref a, new float2(30f, -20f), out float d1);
            float s2 = SpineNearest.NearestArc(ref a, wrong, new float2(30f, -20f), out float d2);
            Check(nulls && Same(sa, sb) && Same(da, db) && Same(s1, s2) && Same(d1, d2) && !SpineNearest.Beyond(null, float2.zero, 1f), "spine/SN84-3",
                  "no bounds for an empty or one-point spine; no bounds or another spine's bounds = the full scan; Beyond without bounds is false");
        }

        private static void Measure()
        {
            // Corwen-like (r82 logs: 11 runs, trails of 105, 942 and 2198 m, 494477 m2 of runs; 5 lifts; 125 skiers adopted at noon)
            float[] lengths = { 105f, 942f, 2198f, 620f, 780f, 1150f, 1340f, 860f, 450f, 1020f, 1600f };
            var r = new Unity.Mathematics.Random(0xC0A7u);
            var us = new UniformSpine[lengths.Length];
            var bs = new SpineBounds[lengths.Length];
            for (int i = 0; i < lengths.Length; i++)
            {
                us[i] = Spine(ref r, lengths[i], new float2(r.NextFloat(-1500f, 1500f), r.NextFloat(-1500f, 1500f)));
                bs[i] = SpineNearest.Bounds(ref us[i]);
            }
            var tops = new float2[5];
            for (int t = 0; t < tops.Length; t++)
                tops[t] = us[t * 2].Pos[0] + new float2(20f, -15f);   // each top at the start of one run, near the others or not
            var skiers = new (int spine, float2 at)[125];
            for (int k = 0; k < skiers.Length; k++)
            {
                int sp = (int)(r.NextUInt() % (uint)lengths.Length);
                us[sp].Sample(r.NextFloat(0f, us[sp].LengthM), out float2 p, out float2 tan, out float half);
                skiers[k] = (sp, p + new float2(tan.y, -tan.x) * r.NextFloat(-half, half));
            }
            const int reps = 20;
            double topsFull = 0, topsPruned = 0, adoptFull = 0, adoptPruned = 0;
            int scansFull = 0, scansPruned = 0;
            float sink = 0f;
            for (int rep = 0; rep < reps; rep++)
            {
                var sw = Stopwatch.StartNew();
                foreach (float2 top in tops)
                    for (int i = 0; i < us.Length; i++)
                    {
                        sink += SkiCarrierRules.NearestArc(ref us[i], top, out float d);
                        scansFull++;
                    }
                topsFull += sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                foreach (float2 top in tops)
                    for (int i = 0; i < us.Length; i++)
                    {
                        if (SpineNearest.Beyond(bs[i], top, SkiCarrierRules.GlideMaxM))
                            continue;
                        sink += SpineNearest.NearestArc(ref us[i], bs[i], top, out float d);
                        scansPruned++;
                    }
                topsPruned += sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                foreach ((int sp, float2 at) in skiers)
                    sink += SkiCarrierRules.NearestArc(ref us[sp], at, out float d);
                adoptFull += sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                foreach ((int sp, float2 at) in skiers)
                    sink += SpineNearest.NearestArc(ref us[sp], bs[sp], at, out float d);
                adoptPruned += sw.Elapsed.TotalMilliseconds;
            }
            // the first rep pays .NET's tier-0 compile; the mean over reps is the figure
            topsFull /= reps; topsPruned /= reps; adoptFull /= reps; adoptPruned /= reps;
            Report.Add(FormattableString.Invariant(
                $"SN84-4 Corwen-like, host .NET 8, mean of {reps}: lift tops (5 x 11 spines) full {topsFull:F3} ms ({scansFull / reps} scans) vs pruned {topsPruned:F3} ms ({scansPruned / reps} scans after Beyond); ") +
                FormattableString.Invariant($"adoption reads (125 skiers) full {adoptFull:F3} ms vs pruned {adoptPruned:F3} ms; ratio tops {topsFull / math.max(1e-6, topsPruned):F1}x, adoption {adoptFull / math.max(1e-6, adoptPruned):F1}x (sink {sink % 1f:F2})"));
            Check(topsPruned * 3.0 < topsFull && adoptPruned * 3.0 < adoptFull, "spine/SN84-4",
                  FormattableString.Invariant($"the pruned reads take under a third of the full scans: tops {topsPruned:F3} vs {topsFull:F3} ms, adoption {adoptPruned:F3} vs {adoptFull:F3} ms"));
        }

        private static void AdoptRules()
        {
            bool holds = SkiCarrierRules.AdoptHolds(true, 0) && SkiCarrierRules.AdoptHolds(true, SkiCarrierRules.MaxAdoptHolds - 1) &&
                         !SkiCarrierRules.AdoptHolds(true, SkiCarrierRules.MaxAdoptHolds) && !SkiCarrierRules.AdoptHolds(false, 0);
            Check(holds, "adopt/AD84-1",
                  "a frame with spine or graph work holds the adoption's start, at most MaxAdoptHolds frames; a quiet frame starts it");
            bool step = SkiCarrierRules.AdoptStepGoesOn(50.0, 0) && SkiCarrierRules.AdoptStepGoesOn(SkiCarrierRules.AdoptStepMs - 0.01, 7) &&
                        !SkiCarrierRules.AdoptStepGoesOn(SkiCarrierRules.AdoptStepMs, 1) && SkiCarrierRules.AdoptStepMs <= 3.0;
            Check(step, "adopt/AD84-2",
                  $"a step adopts one carrier whatever it costs, then more while under {SkiCarrierRules.AdoptStepMs} ms (at most 3 ms: the frame bar is 8)");
            // the type swap on stand-in types (type index = the int): Static (3) off, Stopped (9) and LivePath (11) on, once each
            List<int> swapped = SkiCarrierRules.SwapTypes(new List<int> { 1, 3, 5, 9 }, x => x, 3, new[] { 9, 11 });
            List<int> none = SkiCarrierRules.SwapTypes(new List<int> { 1, 5 }, x => x, 3, new[] { 9, 11 });
            var keyed = SkiCarrierRules.SwapTypes<(int Index, bool ReadOnly), int>(new List<(int Index, bool ReadOnly)> { (1, false), (3, true) }, x => x.Index, (3, false), new (int Index, bool ReadOnly)[] { (9, false) });
            Check(swapped.SequenceEqual(new[] { 1, 5, 9, 11 }) && none.SequenceEqual(new[] { 1, 5, 9, 11 }) &&
                  keyed.Select(x => x.Index).SequenceEqual(new[] { 1, 9 }), "adopt/AD84-3",
                  "the gear archetype = the prefab's types without Static, with Stopped and LivePath once (by type index: an access mode never keeps Static)");
        }

        private static string Read(string file) => File.ReadAllText(Path.Combine(Dir, file));

        /// <summary>Method names declared in the partial files of a system (8-space members with an access modifier).</summary>
        private static HashSet<string> Declared(string prefix)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var rx = new Regex(@"^        (?:private|internal|public|protected)\b[^=;(\r\n]*?\b([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Multiline);
            foreach (string f in Directory.GetFiles(Dir, prefix + "*.cs"))
                foreach (Match m in rx.Matches(File.ReadAllText(f)))
                    names.Add(m.Groups[1].Value);
            return names;
        }

        private static HashSet<string> Listed(string text, string field)
        {
            int at = text.IndexOf(field + " =", StringComparison.Ordinal);
            if (at < 0)
                return new HashSet<string>();
            int open = text.IndexOf('{', at), close = text.IndexOf("};", open, StringComparison.Ordinal);
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(text.Substring(open, close - open), "\"([A-Za-z_][A-Za-z0-9_]*)\""))
                set.Add(m.Groups[1].Value);
            return set;
        }

        private static void Sources()
        {
            if (!Check(Directory.Exists(Dir), "r84/SRC84", "the sources are found from " + Directory.GetCurrentDirectory()))
                return;
            string sys = Read("SkiCarrierSystem.cs"), graph = Read("SkiCarrierSystem.Graph.cs");
            Check(sys.Contains("sp.Bounds = SpineNearest.Bounds(ref sp.U);") && !sys.Contains("SkiCarrierRules.NearestArc(") &&
                  Regex.Matches(sys, @"SpineNearest\.NearestArc\(ref \w+\.U, \w+\.Bounds,").Count == 4, "r84/SRC84",
                  "AddSpine builds the bounds with the spine; the four nearest-arc reads (Reproject, Rehost, StartsAtTop, AdoptOne) are pruned");
            Check(Regex.IsMatch(sys, @"if \(SpineNearest\.Beyond\(sp\.Bounds, top\.xz, SkiCarrierRules\.GlideMaxM\)\)\s*return false;\s*s = SpineNearest\.NearestArc"),
                  "r84/SRC84", "StartsAtTop drops a spine beyond GlideMaxM before its scan");
            Check(sys.Contains("SkiCarrierRules.AdoptHolds(m_SpineWork, m_AdoptHolds)") && sys.Contains("SkiCarrierRules.AdoptStepGoesOn(SkiWaitProbe.Ms(t0), done)") &&
                  sys.Contains("m_SpineWork = false;") && sys.Contains("m_SpineWork = true;") && graph.Contains("m_SpineWork = true;") &&
                  sys.Contains("|| !SeatedOn(body, v))") && sys.Contains("if (!Live(v) || !em.HasComponent<SkiCustodyVehicle>(v))"),
                  "r84/SRC84", "the adoption holds on spine work, steps under the cap, and checks each carrier again at its step (gone: skipped; nobody seated: deleted)");
            int end = sys.IndexOf("m_Sections.End(ms, m_Simulation.frameIndex);", StringComparison.Ordinal);
            Check(end > 0 && sys.IndexOf("FlushLoadLine();", StringComparison.Ordinal) > end && !Regex.IsMatch(sys, @"Mod\.Log\.Info\(\$""Skiers \[load\]"),
                  "r84/SRC84", "the Skiers [load] line is written after the frame's timer (FlushLoadLine), never inside the adopt section");
            Check(sys.Contains("bool live = kind.Live.Valid;") && sys.Contains("Live = LiveGearArchetype(a)"), "r84/SRC84",
                  "a gear entity is created from the swapped archetype when it was made, else the old four changes");

            // the warm walks
            HashSet<string> carrier = Declared("SkiCarrierSystem"), rider = Declared("SkiRiderSystem");
            HashSet<string> play = Listed(Read("SkiCarrierSystem.PlayWarm.cs"), "PlayWarmMethods"), day = Listed(Read("SkiRiderSystem.DayWarm.cs"), "DayWarmMethods");
            var stalePlay = play.Where(n => !carrier.Contains(n)).ToList();
            var staleDay = day.Where(n => !rider.Contains(n)).ToList();
            Check(play.Count > 40 && stalePlay.Count == 0, "r84/SRC84", $"every play warm root is declared in SkiCarrierSystem ({play.Count}); stale: {string.Join(", ", stalePlay)}");
            Check(day.Count > 15 && staleDay.Count == 0, "r84/SRC84", $"every day warm root is declared in SkiRiderSystem ({day.Count}); stale: {string.Join(", ", staleDay)}");
            string[] hotPlay = { "OnTopHandoff", "Adopt", "AdoptOne", "UpdateGraph", "OpenPass", "BuildGeometry", "SyncSpines", "BuildOneRun", "CreateCarrier" };
            string[] hotDay = { "Intercept", "TakeSolo", "OutingScan", "InterceptGroup", "Proximity", "UnloadAtTop", "BoardFrom", "LinePass" };
            Check(hotPlay.All(play.Contains) && hotDay.All(day.Contains), "r84/SRC84",
                  "the top handoff, the adoption, the graph, the intercept, the outing scan and the proximity pass are warmed");
            string rs = Read("SkiRiderSystem.cs"), rday = Read("SkiRiderSystem.Day.cs");
            Check(Regex.IsMatch(sys, @"if \(mode == GameMode\.Game\)\s*\{\s*StartRouteWarm\(\);[^\n]*\n\s*StartPlayWarm\(\);") &&
                  Regex.IsMatch(rs, @"if \(mode == GameMode\.Game\)\s*\{\s*StartLunchWarm\(\);[^\n]*\n\s*StartDayWarm\(\);"), "r84/SRC84",
                  "both walks start at the Game-mode preload");
            Check(sys.Contains("NotePlayWarmAtHandoff();") && sys.Contains("NotePlayWarmAtAdopt();") && sys.IndexOf("FlushPlayWarmLine();", StringComparison.Ordinal) > end &&
                  rday.Contains("NoteDayWarmAtIntercept();") && rs.Contains("FlushDayWarmLine();"), "r84/SRC84",
                  "each walk notes whether it was ready at its first use and logs after the frame's timer");
            Check(rs.Contains("\"retire\", \"intercept\")") && rs.Contains("SecIntercept = 7") &&
                  Regex.IsMatch(rday, @"m_Sections\.Lap\(SecDay\);[^\n]*\n\s*Intercept\((passFrame)?\);\s*m_Sections\.Lap\(SecIntercept\);"), "r84/SRC84",
                  "the Riders [cost] line names the intercept apart from the day (the r82 check's 11.71 ms day)");
        }
    }
}
