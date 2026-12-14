// Headless tests for the old-run conversion (1.1, PLAN-1.1 T5): TrailConvertFit.cs and TrailConvertRules.cs. Cases:
// - MB-F1 parity: the game's fit (ConvertFit) and T0's spike fit (tests/TrailSpikes TrailFit + S1Fit) give the same class and area error on
//   every corpus run (captures, realized, Corwen 1.0.5, torture 1.0.5, synthetic)
// - MB-K the five run kinds (trail kind, features, two-way cat track, the band pin W21), an unknown kind
// - MB-Y Y-runs (a network: one trail per spine, branches anchored, paid split), MB-B blobs to bowls, MB-A aspect under 2.5,
//   MB-G glades (bowls, tree retag), MB-GN guns and lights (carried on a trail, on a wide groomed corridor too)
// - MB-W wide groomed runs (T333, DECISIONS 770): a groomed run that fails the ribbon test is one wide groomed corridor down its fall
//   line (grooming, features, band, paid kept; coverage of the old outline), the same outline natural stays a bowl
// - MB-CT a snowmaking cat track (two-way, snowmaking, pack seed), a cat track that cannot convert; MB-CT-F a pending cat track is
//   never frozen while the card waits (critic 2026-12-04 item 6: its lodges keep their supply)
// - MB-S two signs (each run keeps its own money), MB-U unpaid runs, MB-L a run that cannot convert (the refund, the totals)
// - MB-SH the trail shape (point step, control nodes, direction), MB-SN the snow seed, MB-M the bowl mask, MB-P paid shares
// - MB-C the Corwen and torture 1.0.5 saves: every bound run planned, money conserved, the class table
// - Graph.cs MB-RG (1.1 S1b): the run graph on the converted Corwen and torture layouts (run ends onto another run; synthetic valley lifts)
// - Links.cs MB-LK (T339): the served rule's run-link graph on the converted layouts (pruned = brute force, reuse, time)
// - Spacing.cs MB-SP (T339): an old run's gun and light spacing carried into its trails
// - Signs.cs MB-SG (1.1 wave 4): the trail signs on the converted Corwen and torture layouts (signposts at decision points)
// - MB-D determinism: a second plan is identical; JoinEnds.cs MB-JE1..JE3: a loose end joins a trail its corridor touches (Corwen)
// - RoundTrip.cs MB-R1..R6: the load rules over a 1.1 -> 1.0.6 -> 1.1 round trip, a second migration (no-op), an interrupted one
// Run from the repo root: dotnet run --project tests/MigrationBatch/MigrationBatch.csproj -c Release
// Prints `FAIL  where: msg` lines and one SUMMARY line. Environment.ExitCode = failures (the LiftBatch convention). --table prints the
// class of every corpus run.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using TrailSpikes;
using Unity.Mathematics;

namespace MigrationBatch
{
    internal static partial class Program
    {
        private static int s_Failures;
        private static int s_Checks;
        private static bool s_Table;
        private static string s_Root;

        private static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            s_Table = args.Contains("--table");
            s_Root = FindRoot();
            Parity();
            Kinds();
            YRuns();
            Blobs();
            Aspect();
            Glades();
            Guns();
            CatTracks();
            TwoSigns();
            Unpaid();
            Lost();
            Shapes();
            SnowSeed();
            Masks();
            PaidShares();
            Saves();
            RunGraphSaves();
            SignsOnConverted();
            RunLinkSaves();
            SpacingCarried();
            Determinism();
            JoinEndsSynthetic();
            JoinEndsCorwen();
            RoundTripTests();
            Console.WriteLine($"SUMMARY MigrationBatch: {s_Checks} checks, {s_Failures} failure(s)");
            Environment.ExitCode = s_Failures;
            return s_Failures;
        }

        // ------------------------------------------------------------------ helpers

        private static void Check(bool ok, string where, string msg)
        {
            s_Checks++;
            if (ok)
                return;
            s_Failures++;
            Console.WriteLine($"FAIL  {where}: {msg}");
        }

        private static string FindRoot()
        {
            string d = Directory.GetCurrentDirectory();
            while (d != null)
            {
                if (Directory.Exists(Path.Combine(d, "tests", "TrailSpikes", "data")))
                    return d;
                d = Path.GetDirectoryName(d);
            }
            return Directory.GetCurrentDirectory();
        }

        private static string Data(string file) => Path.Combine(s_Root, "tests", "TrailSpikes", "data", file);

        private static RunShape Syn(string id) => Corpus.Synthetic().First(s => s.Id == id);

        private static int KindOf(string kind)
        {
            switch (kind)
            {
                case "CatTrack": return (int)RunKind.CatTrack;
                case "Natural": return (int)RunKind.Natural;
                case "Snowmaking": return (int)RunKind.Snowmaking;
                case "Night": return (int)RunKind.Night;
                default: return (int)RunKind.Groomed;
            }
        }

        internal static OldRun Old(RunShape s, int paid = 1000, byte band = 0, int? kind = null)
        {
            int k = kind ?? KindOf(s.Kind);
            return new OldRun
            {
                Id = s.Id.GetHashCode(),
                Ring = s.Ring,
                Kind = k,
                Features = RunFeatures.FromKind(k, true, k == (int)RunKind.CatTrack),
                HasBinding = true,
                BindingFlags = 1,
                PaidAmount = paid,
                Band = band,
            };
        }

        internal static Func<float2, float> HeightOf(RunShape s) => p => (float)s.Height(p);

        private static float2[] Rect(float2 c, float w, float l)
        {
            return new[] { c + new float2(-w / 2, 0f), c + new float2(w / 2, 0f), c + new float2(w / 2, l), c + new float2(-w / 2, l) };
        }

        private static string ClassName(ConvertClass c)
        {
            switch (c)
            {
                case ConvertClass.Corridor: return "corridor";
                case ConvertClass.Network: return "network";
                case ConvertClass.Bowl: return "bowl";
                case ConvertClass.Lost: return "lost";
                default: return "none";
            }
        }

        private static int PaidOf(ConvertPlan p) => p.Trails.Sum(t => t.Paid);

        // ------------------------------------------------------------------ MB-F1 parity with the spike

        private static List<RunShape> CorpusAll()
        {
            var shapes = new List<RunShape>();
            shapes.AddRange(Corpus.Captures(Path.Combine(s_Root, "tests", "SlopeBatch", "captures")));
            shapes.AddRange(Corpus.Realized(Data("realized-ft5.rings")));
            shapes.AddRange(Corpus.Realized(Data("corwen-1.0.5.rings"), "corwen"));
            shapes.AddRange(Corpus.Realized(Data("torture-1.0.5.rings"), "torture"));
            shapes.AddRange(Corpus.Synthetic());
            return shapes;
        }

        private static void Parity()
        {
            const string W = "MB-F1";
            var opt = new TrailFitOptions();
            List<RunShape> shapes = CorpusAll();
            Check(shapes.Count >= 300, W, $"corpus has {shapes.Count} runs (expected the T0 corpus, 300+)");
            int same = 0, n = 0;
            foreach (RunShape s in shapes)
            {
                n++;
                FitRow row = S1Fit.Measure(s, opt);
                ConvertFitResult fit = ConvertFit.Fit(s.Ring);
                string spike = row.Class;
                string game;
                ConvertMatch m = default;
                if (fit.Fail != null)
                    game = "lost";
                else
                {
                    m = ConvertFit.Compare(s.Ring, fit);
                    bool pass = TrailConvertRules.Matches(m);
                    game = pass ? (fit.Spines.Count > 1 ? "network" : "corridor")
                        : s.Kind == "CatTrack" ? "lost" : ConvertGeo.Area(s.Ring) >= TrailConvertRules.BowlMinM2 ? "bowl" : "lost";
                }
                bool ok = spike == game;
                if (ok && fit.Fail == null && !double.IsNaN(row.AreaErr))
                    ok = Math.Abs(row.AreaErr - m.AreaErr) <= 1e-6 && Math.Abs(row.Xor - m.Xor) <= 1e-6 && Math.Abs(row.Haus - m.HausdorffM) <= 1e-6;
                Check(ok, W, $"{s.Source}/{s.Id}: spike {spike} (err {row.AreaErr:F4}, xor {row.Xor:F4}, haus {row.Haus:F2}) vs game {game} " +
                             $"(err {m.AreaErr:F4}, xor {m.Xor:F4}, haus {m.HausdorffM:F2})");
                if (ok)
                    same++;
                if (s_Table)
                    Console.WriteLine($"  {s.Source,-10} {s.Id,-24} {s.Kind,-9} aspect {fit.Aspect,6:F2} spines {fit.Spines.Count} -> {game}");
            }
            Console.WriteLine($"  MB-F1: {same} of {n} corpus runs give the spike's class and numbers");
        }

        // ------------------------------------------------------------------ MB-K kinds and flags

        private static void Kinds()
        {
            const string W = "MB-K";
            Check(TrailConvertRules.TrailKindOf(RunFeatures.FromKind((int)RunKind.Groomed)) == TrailRules.TrailGroomed, W, "Groomed -> groomed trail");
            Check(TrailConvertRules.TrailKindOf(RunFeatures.FromKind((int)RunKind.Snowmaking)) == TrailRules.TrailGroomed, W, "Snowmaking -> groomed trail");
            Check(TrailConvertRules.TrailKindOf(RunFeatures.FromKind((int)RunKind.Night)) == TrailRules.TrailGroomed, W, "Night -> groomed trail");
            Check(TrailConvertRules.TrailKindOf(RunFeatures.FromKind((int)RunKind.Natural)) == TrailRules.TrailNatural, W, "Natural -> natural trail");
            Check(TrailConvertRules.TrailKindOf(RunFeatures.FromKind((int)RunKind.CatTrack)) == TrailRules.TrailCatTrack, W, "CatTrack -> cat track trail");
            Check(TrailConvertRules.TrailKindOf(RunFeatures.FromKind(9)) == TrailRules.TrailUnknown, W, "kind 9 -> unknown");

            RunShape straight = Syn("straight-42");
            var expect = new Dictionary<int, (byte Kind, int Flags)>
            {
                [(int)RunKind.Groomed] = (TrailRules.TrailGroomed, 0),
                [(int)RunKind.Snowmaking] = (TrailRules.TrailGroomed, TrailRules.FlagSnowmaking),
                [(int)RunKind.Night] = (TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagLights),
                [(int)RunKind.Natural] = (TrailRules.TrailNatural, 0),
                [(int)RunKind.CatTrack] = (TrailRules.TrailCatTrack, TrailRules.FlagTwoWay | TrailRules.FlagSnowmaking | TrailRules.FlagLights),
            };
            foreach (KeyValuePair<int, (byte Kind, int Flags)> kv in expect)
            {
                ConvertPlan p = TrailConvertRules.Plan(Old(straight, 1200, 0, kv.Key), HeightOf(straight));
                Check(p.Class == ConvertClass.Corridor, W, $"kind {kv.Key}: straight-42 is {ClassName(p.Class)}, expected corridor");
                if (p.Trails.Count == 0)
                    continue;
                Check(p.Trails[0].Kind == kv.Value.Kind, W, $"kind {kv.Key}: trail kind {p.Trails[0].Kind}, expected {kv.Value.Kind}");
                Check(p.Trails[0].Flags == kv.Value.Flags, W, $"kind {kv.Key}: flags {p.Trails[0].Flags}, expected {kv.Value.Flags}");
                Check(p.Trails[0].Paid == 1200, W, $"kind {kv.Key}: paid {p.Trails[0].Paid}, expected 1200 (carried, not charged)");
            }
            ConvertPlan unknown = TrailConvertRules.Plan(Old(straight, 700, 0, 9), null);
            Check(unknown.Class == ConvertClass.Lost && unknown.Why == "FIT" && unknown.Refund == 700, W,
                $"an unknown kind is lost (FIT) with its paid refunded: {ClassName(unknown.Class)} {unknown.Why} {unknown.Refund}");

            // W21: the rated band is pinned on every trail of the run
            for (byte band = 0; band <= 5; band++)
            {
                ConvertPlan p = TrailConvertRules.Plan(Old(straight, 100, band), HeightOf(straight));
                bool pinned = band >= 1 && band <= 4;
                int f = p.Trails.Count > 0 ? p.Trails[0].Flags : 0;
                byte r = p.Trails.Count > 0 ? p.Trails[0].Rating : (byte)255;
                Check(((f & TrailRules.FlagBandPinned) != 0) == pinned, W, $"band {band}: pin bit {(f & TrailRules.FlagBandPinned) != 0}, expected {pinned}");
                Check(r == (pinned ? band : 0), W, $"band {band}: rating {r}, expected {(pinned ? band : 0)}");
                bool read = TrailEditRules.PinnedBand(f, r, out SlopeBand got);
                Check(read == pinned && (!pinned || (byte)got == band), W, $"band {band}: PinnedBand reads {read} {got}");
                Check(TrailEditRules.PinnedBand(TrailEditRules.ClearPin(f), r, out _) == false, W, $"band {band}: a geometry edit clears the pin");
            }
        }

        // ------------------------------------------------------------------ MB-Y, MB-B, MB-A, MB-G, MB-GN

        private static void YRuns()
        {
            const string W = "MB-Y";
            foreach (string id in new[] { "y-run-50-40", "y-run-70-60" })
            {
                RunShape s = Syn(id);
                ConvertPlan p = TrailConvertRules.Plan(Old(s, 5003, 2), HeightOf(s));
                Check(p.Class == ConvertClass.Network, W, $"{id}: {ClassName(p.Class)} ({p.Detail}), expected network");
                Check(p.Trails.Count >= 2, W, $"{id}: {p.Trails.Count} trail(s), expected one per spine (2+)");
                Check(PaidOf(p) == 5003, W, $"{id}: the paid shares add to {PaidOf(p)}, expected 5003");
                Check(p.Trails.All(t => t.Parent < p.Trails.Count && (t.Parent >= 0) == (p.Trails.IndexOf(t) > 0)), W,
                    $"{id}: the main spine is first, every branch names a parent");
                Check(p.Trails.All(t => (t.Flags & TrailRules.FlagBandPinned) != 0 && t.Rating == 2), W, $"{id}: every trail keeps the band (W22 needs it)");
                // each trail is downhill: its first point is at least as high as its last (a feeder arm skis into the junction)
                Func<float2, float> h = HeightOf(s);
                Check(p.Trails.All(t => h(t.Shape.Pos[0]) >= h(t.Shape.Pos[t.Shape.Count - 1]) - 0.01f), W, $"{id}: every trail runs downhill");
            }
            // a short arm: the fit rejects it as a branch; the run is still one piece
            RunShape sa = Syn("y-run-short-arm");
            ConvertPlan ps = TrailConvertRules.Plan(Old(sa), HeightOf(sa));
            Check(ps.Class != ConvertClass.None, W, $"y-run-short-arm planned ({ClassName(ps.Class)}, {ps.BranchesRejected} branch(es) rejected)");
        }

        private static void Blobs()
        {
            const string W = "MB-B";
            foreach (string id in new[] { "blob-300x220", "blob-500x400" })
            {
                RunShape s = Syn(id);
                ConvertPlan p = TrailConvertRules.Plan(Old(s, 2400, 1), HeightOf(s));
                Check(p.Class == ConvertClass.Bowl, W, $"{id}: {ClassName(p.Class)} ({p.Detail}), expected bowl");
                if (p.Class != ConvertClass.Bowl)
                    continue;
                ConvertTrail t = p.Trails[0];
                Check(p.Trails.Count == 1 && t.Kind == TrailRules.TrailBowl && t.Mask != null && t.Shape == null, W, $"{id}: one bowl trail with a mask");
                double err = Math.Abs(t.AreaM2 - p.OldAreaM2) / p.OldAreaM2;
                Check(err <= 0.03, W, $"{id}: bowl area {t.AreaM2:F0} m2 vs old {p.OldAreaM2:F0} m2 ({err:P1}, at most 3 %)");
                Check(t.Paid == 2400, W, $"{id}: the bowl carries the paid amount ({t.Paid})");
                Check(t.Rating == 1 && (t.Flags & TrailRules.FlagBandPinned) != 0, W, $"{id}: the bowl keeps the band");
                Check(!p.FeaturesDropped, W, $"{id}: a natural run drops nothing");
            }
        }

        private static void Aspect()
        {
            const string W = "MB-A";
            // the aspect is reported, never a gate: rect-100x240 is under 2.5 (route^2 / area) and the ribbon test alone decides
            foreach (string id in new[] { "rect-100x240", "rect-120x240", "rect-160x240", "rect-150x300" })
            {
                RunShape s = Syn(id);
                ConvertPlan p = TrailConvertRules.Plan(Old(s), HeightOf(s));
                ConvertFitResult fit = ConvertFit.Fit(s.Ring);
                bool match = fit.Fail == null && TrailConvertRules.Matches(ConvertFit.Compare(s.Ring, fit));
                // groomed: a corridor either way (T333: no match = one wide groomed corridor, never a bowl)
                Check(p.Class == ConvertClass.Corridor || (match && p.Class == ConvertClass.Network), W,
                    $"{id} (aspect {p.Aspect:F2}): {ClassName(p.Class)} {p.Detail}, the ribbon test says {(match ? "match" : "no match")}");
                Check(match || p.Detail == TrailConvertRules.WideDetail, W, $"{id}: no match is the wide groomed corridor ({p.Detail})");
                if (s_Table)
                    Console.WriteLine($"  MB-A {id}: aspect {p.Aspect:F2} -> {ClassName(p.Class)}");
            }
            // The T0 synthetic runs all fit above 2.5 (the fit's route runs out to the outline). Short, wide pieces go under it: squares and
            // stubby rectangles on a 35 % slope. Each must take the class the ribbon test gives, never a class from the aspect.
            int under = 0, underTrail = 0;
            foreach ((float w, float l) in new[] { (200f, 200f), (250f, 300f), (180f, 220f), (300f, 260f), (90f, 110f) })
            {
                float2[] ring = Rect(new float2(4000f, 900f), w, l);
                var s = new RunShape { Id = $"stub-{w:0}x{l:0}", Kind = "Groomed", Ring = ring, HeightFn = q => 1500.0 - 0.35 * (q.y - 900.0) };
                ConvertPlan p = TrailConvertRules.Plan(Old(s), HeightOf(s));
                ConvertFitResult fit = ConvertFit.Fit(ring);
                bool match = fit.Fail == null && TrailConvertRules.Matches(ConvertFit.Compare(ring, fit));
                bool bigEnough = p.OldAreaM2 >= TrailConvertRules.BowlMinM2;
                // groomed stubs: no match and big enough = the wide groomed corridor (T333), never a bowl
                ConvertClass want = match ? (fit.Spines.Count > 1 ? ConvertClass.Network : ConvertClass.Corridor) : bigEnough ? ConvertClass.Corridor : ConvertClass.Lost;
                Check(p.Class == want, W, $"{s.Id} (aspect {p.Aspect:F2}): {ClassName(p.Class)} ({p.Detail}), the ribbon test gives {ClassName(want)}");
                if (p.Aspect > 0 && p.Aspect < TrailConvertRules.AspectHint)
                {
                    under++;
                    if (p.Class == ConvertClass.Corridor || p.Class == ConvertClass.Network)
                        underTrail++;
                }
                if (s_Table)
                    Console.WriteLine($"  MB-A {s.Id}: aspect {p.Aspect:F2}, area err {p.Match.AreaErr:F3} -> {ClassName(p.Class)}");
            }
            Check(under > 0, W, "the stub fixtures hold runs under the 2.5 aspect");
            Console.WriteLine($"  MB-A: {under} stub run(s) under aspect 2.5, {underTrail} of them still a trail (the ribbon test decides)");
        }

        private static void Glades()
        {
            const string W = "MB-G";
            for (int g = 0; g < 3; g++)
            {
                RunShape s = Syn($"glade-{g}");
                ConvertPlan p = TrailConvertRules.Plan(Old(s), HeightOf(s));
                Check(p.Class == ConvertClass.Bowl || p.Class == ConvertClass.Corridor || p.Class == ConvertClass.Network, W,
                    $"glade-{g}: {ClassName(p.Class)}, expected a bowl or a trail (a glade is never lost)");
                // trees: every tree inside the old outline goes to a trail of the plan
                float2 lo = s.Ring[0], hi = s.Ring[0];
                foreach (float2 q in s.Ring)
                {
                    lo = math.min(lo, q);
                    hi = math.max(hi, q);
                }
                int inside = 0, tagged = 0;
                for (float x = lo.x; x <= hi.x; x += 23f)
                    for (float z = lo.y; z <= hi.y; z += 23f)
                    {
                        var q = new float2(x, z);
                        if (!ConvertGeo.Inside(q, s.Ring))
                            continue;
                        inside++;
                        int i = TrailConvertRules.RetagIndex(p, q);
                        if (i >= 0 && i < p.Trails.Count)
                            tagged++;
                    }
                Check(inside > 50 && tagged == inside, W, $"glade-{g}: {tagged} of {inside} trees re-tagged to a trail");
            }
            // a network: a tree on an arm goes to that arm's trail
            RunShape y = Syn("y-run-50-40");
            ConvertPlan py = TrailConvertRules.Plan(Old(y), HeightOf(y));
            if (py.Trails.Count >= 2)
            {
                for (int i = 0; i < py.Trails.Count; i++)
                {
                    TrailShape t = py.Trails[i].Shape;
                    float2 mid = t.Pos[t.Count / 2];
                    int got = TrailConvertRules.RetagIndex(py, mid);
                    bool onIt = got == i || TrailRules.Hits(py.Trails[got].Shape, mid, 0f, out _);
                    Check(onIt, W, $"y-run-50-40: a tree on trail {i}'s middle goes to trail {got}");
                }
            }
            var lost = new ConvertPlan { Class = ConvertClass.Lost };
            Check(TrailConvertRules.RetagIndex(lost, new float2(0f, 0f)) == -1, W, "a lost run re-tags nothing (its trees go with the area at Keep)");
        }

        private static void Guns()
        {
            const string W = "MB-GN";
            RunShape s = Syn("straight-56");
            ConvertPlan night = TrailConvertRules.Plan(Old(s, 900, 0, (int)RunKind.Night), HeightOf(s));
            Check(night.Trails.Count == 1 && (night.Trails[0].Flags & (TrailRules.FlagSnowmaking | TrailRules.FlagLights)) ==
                  (TrailRules.FlagSnowmaking | TrailRules.FlagLights), W, "a night run keeps snowmaking and lights on its trail");
            Check(!night.FeaturesDropped, W, "a night run that becomes a trail drops nothing");
            // T333 (DECISIONS 770): a wide gun or night run is a wide groomed corridor: it keeps its guns and lights, drops nothing
            RunShape blob = Syn("blob-500x400");
            foreach ((int k, int want) in new[] { ((int)RunKind.Snowmaking, TrailRules.FlagSnowmaking),
                                                  ((int)RunKind.Night, TrailRules.FlagSnowmaking | TrailRules.FlagLights) })
            {
                ConvertPlan wide = TrailConvertRules.Plan(Old(blob, 900, 0, k), HeightOf(blob));
                Check(wide.Class == ConvertClass.Corridor && wide.Detail == TrailConvertRules.WideDetail && wide.Trails.Count == 1 &&
                      wide.Trails[0].Kind == TrailRules.TrailGroomed, W, $"kind {k}: a wide gun blob is a wide groomed corridor ({ClassName(wide.Class)} {wide.Detail})");
                Check(wide.Trails.Count == 1 && (wide.Trails[0].Flags & (TrailRules.FlagSnowmaking | TrailRules.FlagLights)) == want && !wide.FeaturesDropped,
                      W, $"kind {k}: the wide corridor keeps its snowmaking and lights");
            }
            // a natural blob stays a bowl (it never had guns or lights to drop)
            ConvertPlan natural = TrailConvertRules.Plan(Old(blob, 900, 0, (int)RunKind.Natural), HeightOf(blob));
            Check(natural.Class == ConvertClass.Bowl && !natural.FeaturesDropped, W, $"a natural blob is a bowl ({ClassName(natural.Class)})");
            TrailConvertRules.Totals(new[] { night, natural }, out _, out _, out _, out _, out _, out _, out _, out int dropped);
            Check(dropped == 0, W, $"totals count {dropped} run(s) with dropped features, expected 0");
            WideGroomed();
        }

        // ------------------------------------------------------------------ MB-W wide groomed runs (T333, DECISIONS 770)

        /// <summary>MB-W: a wide groomed run (it fails the ribbon test, at least 2,500 m2) becomes ONE groomed corridor down its fall line,
        /// as wide as the outline (at most the tool's 400 m), keeping grooming, features, band and paid; the same outline as a natural run
        /// stays a bowl. The corridor covers the old outline: at least 90 % of the old area lies under the ribbon (75 % when the run is
        /// wider than the tool's 400 m, which keeps its middle 400 m), and the XOR with the old outline is within the ribbon test's 25 %.</summary>
        private static void WideGroomed()
        {
            const string W = "MB-W";
            foreach (string id in new[] { "blob-300x220", "blob-500x400", "glade-0", "glade-1", "glade-2" })
            {
                RunShape s = Syn(id);
                Func<float2, float> h = HeightOf(s);
                OldRun groomed = Old(s, 2400, 2, (int)RunKind.Groomed);
                ConvertPlan p = TrailConvertRules.Plan(groomed, h);
                ConvertPlan nat = TrailConvertRules.Plan(Old(s, 2400, 2, (int)RunKind.Natural), h);
                Check(nat.Class == ConvertClass.Bowl || nat.Class == ConvertClass.Corridor || nat.Class == ConvertClass.Network, W,
                      $"{id} natural: {ClassName(nat.Class)} (a bowl, or a trail when the ribbon test matches)");
                if (nat.Class == ConvertClass.Bowl)
                {
                    Check(p.Class == ConvertClass.Corridor && p.Detail == TrailConvertRules.WideDetail, W,
                          $"{id} groomed: {ClassName(p.Class)} {p.Detail}, expected the wide groomed corridor");
                }
                else
                    Check(p.Class == nat.Class, W, $"{id}: a run that matches the ribbon test takes the same class groomed or natural");
                if (p.Detail != TrailConvertRules.WideDetail || p.Trails.Count != 1)
                    continue;
                ConvertTrail t = p.Trails[0];
                Check(t.Kind == TrailRules.TrailGroomed && t.Mask == null && t.Shape != null && TrailRules.Refusal(t.Shape) == null, W,
                      $"{id}: one groomed trail the trail rules accept");
                Check(t.Paid == 2400 && t.Rating == 2 && (t.Flags & TrailRules.FlagBandPinned) != 0, W, $"{id}: paid and band carried");
                Check(h(t.Shape.Pos[0]) >= h(t.Shape.Pos[t.Shape.Count - 1]), W, $"{id}: the wide corridor runs downhill");
                // coverage over a 4 m grid of the outline's bounds
                float2 lo = s.Ring[0], hi = s.Ring[0];
                foreach (float2 q in s.Ring)
                {
                    lo = math.min(lo, q);
                    hi = math.max(hi, q);
                }
                float maxW = t.Shape.Width.Max();
                int inside = 0, insideHit = 0, hit = 0, hitOutside = 0;
                for (float x = lo.x - 20f; x <= hi.x + 20f; x += 4f)
                    for (float z = lo.y - 20f; z <= hi.y + 20f; z += 4f)
                    {
                        var q = new float2(x, z);
                        bool inOld = ConvertGeo.Inside(q, s.Ring);
                        bool onTrail = TrailConvertRules.OnRibbon(t.Shape, q);
                        if (inOld) inside++;
                        if (inOld && onTrail) insideHit++;
                        if (onTrail) hit++;
                        if (onTrail && !inOld) hitOutside++;
                    }
                double covered = inside > 0 ? (double)insideHit / inside : 0, spill = hit > 0 ? (double)hitOutside / hit : 1;
                double xor = inside > 0 ? (double)(hitOutside + inside - insideHit) / inside : 1;
                bool clamped = maxW >= TrailRules.MaxWidthM - 0.01f;
                Check(covered >= (clamped ? 0.75 : 0.90), W, $"{id}: the corridor covers {covered:P1} of the old run (width up to {maxW:F0} m)");
                // the ribbon test's own yardstick: the XOR with the old outline at most XorTol (a ragged glade edge spills into its notches)
                Check(xor <= TrailConvertRules.XorTol, W, $"{id}: XOR {xor:P1} of the old area (at most {TrailConvertRules.XorTol:P0}; spill {spill:P1})");
                if (s_Table)
                    Console.WriteLine($"  MB-W {id}: {t.Shape.Count} points, length {TrailRules.LengthM(t.Shape):F0} m, width {t.Shape.Width.Min():F0}-{maxW:F0} m, " +
                                      $"covers {covered:P1}, spill {spill:P1}, XOR {xor:P1}");
            }
            // every groomed corpus run that fails the ribbon test (hand-drawn captures, realized, saves): the wide corridor's XOR
            int wideN = 0, bowlN = 0;
            double worst = 0;
            string worstId = "";
            foreach (RunShape s in CorpusAll())
            {
                if (s.Kind == "Natural" || s.Kind == "CatTrack")
                    continue;
                ConvertPlan p = TrailConvertRules.Plan(Old(s), HeightOf(s));
                if (p.Detail == TrailConvertRules.WideDetail)
                {
                    wideN++;
                    double x = p.Trails.Count == 1 ? TrailConvertRules.RibbonXor(p.Trails[0].Shape, s.Ring) : double.NaN;
                    Check(p.Class == ConvertClass.Corridor && x <= TrailConvertRules.WideMaxXor, W,
                          $"{s.Source}/{s.Id}: a wide corridor within the XOR guard ({x:P1})");
                    if (!(x <= worst))
                    {
                        worst = x;
                        worstId = s.Source + "/" + s.Id;
                    }
                    if (s_Table)
                        Console.WriteLine($"  MB-W corpus {s.Source}/{s.Id}: {ClassName(p.Class)} {p.Detail}, XOR {x:P1}");
                }
                else if (p.Class == ConvertClass.Bowl)
                {
                    bowlN++;
                    Check(p.Detail != null && p.Detail.Contains("+Wide"), W, $"{s.Source}/{s.Id}: a groomed bowl only after the wide shape failed ({p.Detail})");
                    if (s_Table)
                        Console.WriteLine($"  MB-W corpus {s.Source}/{s.Id}: bowl {p.Detail}");
                }
            }
            Console.WriteLine($"  MB-W: {wideN} groomed corpus run(s) take the wide corridor (worst XOR {worst:P1}, {worstId}); {bowlN} stay a bowl " +
                              $"(a multi-arm outline over the {TrailConvertRules.WideMaxXor:P0} XOR guard)");
            // a groomed run the wide shape cannot hold (a flat outline thinner than one station): the old bowl rule, features dropped
            Check(TrailConvertRules.WideShape(new[] { new float2(0f, 0f), new float2(5f, 0f), new float2(5f, 3f) }, null) == null, W,
                  "an outline shorter than two stations gives no wide shape");
            // the axis: the fall line on a slope, the long axis on flat ground
            float2[] rect = Rect(new float2(0f, 0f), 300f, 120f);   // 300 m across x, 120 m along z
            float2 fall = TrailConvertRules.WideAxis(rect, q => 1000f - 0.3f * q.y);
            Check(math.abs(fall.y) > 0.99f, W, $"on a slope down +z the axis is the fall line ({fall.x:F2}, {fall.y:F2})");
            float2 flat = TrailConvertRules.WideAxis(rect, q => 1000f);
            Check(math.abs(flat.x) > 0.99f, W, $"on flat ground the axis is the long side ({flat.x:F2}, {flat.y:F2})");
        }

        // ------------------------------------------------------------------ MB-CT cat tracks

        private static void CatTracks()
        {
            const string W = "MB-CT";
            RunShape sw = Syn("switchback-12");
            OldRun old = Old(sw, 3890, 0, (int)RunKind.CatTrack);
            old.Features = RunFeatures.FromKind((int)RunKind.CatTrack, true, false);   // guns on, not lit
            old.PackDepthMm = 420;
            old.PackOpen = true;
            ConvertPlan p = TrailConvertRules.Plan(old, HeightOf(sw));
            Check(p.Class == ConvertClass.Corridor, W, $"switchback-12 cat track: {ClassName(p.Class)} ({p.Detail}), expected corridor");
            if (p.Trails.Count > 0)
            {
                ConvertTrail t = p.Trails[0];
                Check(t.Kind == TrailRules.TrailCatTrack, W, "kind cat track");
                Check((t.Flags & TrailRules.FlagTwoWay) != 0, W, "a converted cat track is two-way (the cat track tool's trails are)");
                Check((t.Flags & TrailRules.FlagSnowmaking) != 0 && (t.Flags & TrailRules.FlagLights) == 0, W,
                    $"guns on and unlit: snowmaking only (flags {t.Flags})");
                SkiTrailSnow[] seed = TrailConvertRules.SnowSeed(t.Shape, TrailRules.DefaultStepCm, _ => old.PackDepthMm);
                Check(seed.Length > 0 && seed.All(e => e.m_DepthMm == 420), W, "the made pack seeds every snow segment");
                Check(t.Paid == 3890, W, "the cat track carries its paid amount");
            }
            // a cat track that fails the ribbon test is lost (never a bowl: a mask has no graded line)
            RunShape blob = Syn("blob-300x220");
            ConvertPlan pb = TrailConvertRules.Plan(Old(blob, 2110, 0, (int)RunKind.CatTrack), HeightOf(blob));
            Check(pb.Class == ConvertClass.Lost && pb.Why == "CAT_TRACK" && pb.Refund == 2110, W,
                $"a blob cat track: {ClassName(pb.Class)} {pb.Why} refund {pb.Refund}, expected lost CAT_TRACK 2110");

            // critic 2026-12-04 item 6: while the card waits, every old run freezes but the cat track, which keeps its lodges supplied
            foreach (RunKind k in new[] { RunKind.Groomed, RunKind.Snowmaking, RunKind.Night, RunKind.Natural })
                Check(TrailConvertRules.Freezes(RunFeatures.FromKind((int)k)), W + "-F", $"a pending {k} run freezes");
            Check(!TrailConvertRules.Freezes(RunFeatures.FromKind((int)RunKind.CatTrack)) &&
                  !TrailConvertRules.Freezes(RunFeatures.FromKind((int)RunKind.CatTrack, true, true)), W + "-F",
                  "a pending cat track (with or without guns and lights) stays in service: its lodges keep their supply");
            Check(TrailConvertRules.Freezes(RunFeatures.FromKind(9)), W + "-F", "an unknown kind freezes (as before)");
        }

        // ------------------------------------------------------------------ MB-S, MB-U, MB-L

        private static void TwoSigns()
        {
            const string W = "MB-S";
            // two runs of two resorts (signs) with different money and flags: each plan carries only its own run's values
            RunShape a = Syn("straight-28"), b = Syn("y-run-70-60");
            OldRun oa = Old(a, 1111, 1), ob = Old(b, 7777, 3);
            oa.BindingFlags = 1;
            ob.BindingFlags = 3;
            ConvertPlan pa = TrailConvertRules.Plan(oa, HeightOf(a)), pb = TrailConvertRules.Plan(ob, HeightOf(b));
            Check(PaidOf(pa) == 1111 && PaidOf(pb) == 7777, W, $"paid stays with its run: {PaidOf(pa)} / {PaidOf(pb)}");
            Check(pa.Trails.All(t => t.Rating == 1) && pb.Trails.All(t => t.Rating == 3), W, "each run keeps its own band");
            TrailConvertRules.Totals(new[] { pa, pb }, out int c, out int n, out _, out _, out int trails, out _, out int bands, out _);
            Check(c == 1 && n == 1 && trails == pa.Trails.Count + pb.Trails.Count && bands == 2, W,
                $"totals over two resorts: {c} corridor, {n} network, {trails} trails, {bands} bands kept");
        }

        private static void Unpaid()
        {
            const string W = "MB-U";
            foreach (int paid in new[] { 0, -50 })
            {
                foreach (string id in new[] { "straight-35", "y-run-50-40", "blob-500x400" })
                {
                    RunShape s = Syn(id);
                    ConvertPlan p = TrailConvertRules.Plan(Old(s, paid), HeightOf(s));
                    Check(p.Trails.All(t => t.Paid == 0), W, $"{id} paid {paid}: every trail holds 0");
                }
                ConvertPlan lost = TrailConvertRules.Plan(new OldRun { Id = 1, Ring = Rect(new float2(0f, 0f), 20f, 60f), Kind = 3, PaidAmount = paid }, null);
                Check(lost.Refund == 0, W, $"a lost unpaid run refunds 0 (paid {paid}), got {lost.Refund}");
            }
        }

        private static void Lost()
        {
            const string W = "MB-L";
            // a small blob (under 2,500 m2) that fails the ribbon test: lost, refunded in full at Keep trails
            var ring = new List<float2>();
            for (int i = 0; i < 24; i++)
            {
                double t = 2 * Math.PI * i / 24;
                ring.Add(new float2((float)(28 * Math.Cos(t)), (float)(22 * Math.Sin(t))));
            }
            var old = new OldRun { Id = 5, Ring = ring.ToArray(), Kind = (int)RunKind.Groomed, Features = RunFeatures.FromKind(0), PaidAmount = 640, HasBinding = true };
            ConvertPlan p = TrailConvertRules.Plan(old, null);
            Check(p.OldAreaM2 < TrailConvertRules.BowlMinM2, W, $"the blob is {p.OldAreaM2:F0} m2");
            Check(p.Class == ConvertClass.Lost && p.Why == "SMALL" && p.Refund == 640 && p.Trails.Count == 0, W,
                $"a small blob: {ClassName(p.Class)} {p.Why} refund {p.Refund}, expected lost SMALL 640");
            // no outline
            ConvertPlan none = TrailConvertRules.Plan(new OldRun { Id = 6, Ring = new float2[2], Kind = 0, PaidAmount = 10 }, null);
            Check(none.Class == ConvertClass.Lost && none.Detail == "NoOutline" && none.Refund == 10, W, "a run without an outline is lost");
            // refused at apply (the bowl rules or the terrain): lost with the full refund, its trails dropped
            RunShape s = Syn("straight-42");
            OldRun os = Old(s, 1500);
            ConvertPlan pa = TrailConvertRules.Plan(os, HeightOf(s));
            TrailConvertRules.LoseAtApply(pa, os, "TOO_FLAT");
            Check(pa.Class == ConvertClass.Lost && pa.Why == "FIT" && pa.Detail == "TOO_FLAT" && pa.Refund == 1500 && pa.Trails.Count == 0, W,
                "a trail refused at apply makes the run lost, refunded in full");
            RunShape blob = Syn("blob-300x220");
            OldRun ob = Old(blob, 800);
            ConvertPlan pb = TrailConvertRules.Plan(ob, HeightOf(blob));
            TrailConvertRules.LoseAtApply(pb, ob, "OVERLAP");
            Check(pb.Why == "BOWL", W, "a bowl refused at apply is lost as BOWL");
            // what the player sees: the totals the card shows
            TrailConvertRules.Totals(new[] { p, pa, pb }, out _, out _, out _, out int lostN, out int trails, out int refund, out _, out _);
            Check(lostN == 3 && trails == 0 && refund == 640 + 1500 + 800, W, $"totals: {lostN} lost, refund {refund}");
        }

        // ------------------------------------------------------------------ MB-SH, MB-SN, MB-M, MB-P

        private static void Shapes()
        {
            const string W = "MB-SH";
            foreach (string id in new[] { "straight-20", "curve-40", "snake-45", "dogleg-50", "flare-30-90" })
            {
                RunShape s = Syn(id);
                ConvertPlan p = TrailConvertRules.Plan(Old(s), HeightOf(s));
                if (p.Trails.Count == 0 || p.Trails[0].Shape == null)
                {
                    Check(false, W, $"{id}: no trail ({ClassName(p.Class)} {p.Detail})");
                    continue;
                }
                TrailShape t = p.Trails[0].Shape;
                float maxGap = 0f;
                for (int i = 0; i + 1 < t.Count; i++)
                    maxGap = Math.Max(maxGap, math.distance(t.Pos[i], t.Pos[i + 1]));
                Check(maxGap <= TrailRules.PointStepM + 0.01f, W, $"{id}: the widest point gap is {maxGap:F2} m (at most {TrailRules.PointStepM})");
                Check((t.Flags[0] & TrailRules.PointControl) != 0 && (t.Flags[t.Count - 1] & TrailRules.PointControl) != 0, W, $"{id}: control nodes at both ends");
                float[] arc = TrailRules.Arc(t.Pos);
                float last = 0f, maxCtl = 0f;
                for (int i = 1; i < t.Count; i++)
                    if ((t.Flags[i] & TrailRules.PointControl) != 0)
                    {
                        maxCtl = Math.Max(maxCtl, arc[i] - last);
                        last = arc[i];
                    }
                Check(maxCtl <= 1.5f * TrailRules.ControlEveryM + TrailRules.PointStepM, W, $"{id}: control nodes at most {maxCtl:F0} m apart");
                Check(t.Width.All(w => w >= TrailRules.MinWidthM && w <= TrailRules.MaxWidthM), W, $"{id}: widths in the trail range");
                Check(TrailRules.Refusal(t) == null, W, $"{id}: the trail rules accept the shape");
                Func<float2, float> h = HeightOf(s);
                Check(h(t.Pos[0]) >= h(t.Pos[t.Count - 1]), W, $"{id}: the trail starts at the top");
            }
            // Orient: an uphill shape is reversed; a flat or unknown height leaves it
            var up = new TrailShape(3);
            up.Pos[0] = new float2(0f, 0f);
            up.Pos[1] = new float2(0f, 10f);
            up.Pos[2] = new float2(0f, 20f);
            for (int i = 0; i < 3; i++)
                up.Width[i] = 10f + i;
            TrailShape r = TrailConvertRules.Orient(up, q => q.y, false);
            Check(r.Pos[0].y == 20f && r.Width[0] == 12f, W, "an uphill main spine is reversed (widths follow)");
            Check(TrailConvertRules.Orient(up, q => -q.y, true) == up, W, "a downhill shape stays");
            Check(TrailConvertRules.Orient(up, q => float.NaN, false) == up, W, "no height: no change");
            Check(TrailConvertRules.ShapeOf(new ConvertSpine()) == null, W, "an empty spine has no shape");
        }

        private static void SnowSeed()
        {
            const string W = "MB-SN";
            RunShape s = Syn("straight-42");
            ConvertPlan p = TrailConvertRules.Plan(Old(s), HeightOf(s));
            TrailShape t = p.Trails[0].Shape;
            int step = TrailRules.DefaultStepCm;
            SkiTrailSnow[] seed = TrailConvertRules.SnowSeed(t, step, q => (int)(q.y - s.Ring.Min(r => r.y)));
            Check(seed.Length == TrailSnowRules.SegmentCount(TrailRules.LengthM(t), step), W, $"one element per snow segment ({seed.Length})");
            Check(seed.Select(e => e.m_DepthMm).Distinct().Count() > 1, W, "the grid depth varies along the trail");
            Check(TrailConvertRules.SnowSeed(t, step, q => -40).All(e => e.m_DepthMm == 0), W, "a negative depth seeds 0");
            Check(TrailConvertRules.SnowSeed(t, step, null).All(e => e.m_DepthMm == 0), W, "no depth source seeds 0");
            Check(TrailConvertRules.SnowSeed(null, step, null).Length == TrailSnowRules.SegmentCount(0f, step), W, "no shape seeds the minimum count");
        }

        private static void Masks()
        {
            const string W = "MB-M";
            float2[] rect = Rect(new float2(1003.3f, -517.9f), 140f, 260f);
            CoverageMask m = TrailConvertRules.MaskOf(rect, CoverageRules.DefaultStepCm);
            float area = CoverageRules.AreaM2(m);
            Check(Math.Abs(area - 140f * 260f) / (140f * 260f) <= 0.03f, W, $"a 140 x 260 m rectangle: mask {area:F0} m2");
            MaskFacts f = CoverageRules.Facts(m);
            Check(CoverageRules.Refusal(f) == null, W, $"the bowl rules accept it ({CoverageRules.Refusal(f)})");
            Check(CoverageRules.Hits(m, new float2(1003.3f, -517.9f + 130f)) && !CoverageRules.Hits(m, new float2(1003.3f + 90f, -517.9f + 130f)), W,
                "inside hits, outside does not");
            // world-aligned: the same ring shifted by whole cells gives the same cell count
            float cell = CoverageRules.DefaultStepCm / 100f;
            float2[] moved = rect.Select(q => q + new float2(7 * cell, -3 * cell)).ToArray();
            Check(Math.Abs(CoverageRules.AreaM2(TrailConvertRules.MaskOf(moved, CoverageRules.DefaultStepCm)) - area) < 0.01f, W, "cells are world-aligned");
            Check(CoverageRules.AreaM2(TrailConvertRules.MaskOf(null, CoverageRules.DefaultStepCm)) == 0f, W, "no ring, no cells");
        }

        private static void PaidShares()
        {
            const string W = "MB-P";
            int[] s = TrailEditRules.SplitPaid(1001, new[] { 100f, 200f, 50f });
            Check(s.Sum() == 1001, W, $"shares add up ({string.Join(",", s)})");
            Check(TrailEditRules.SplitPaid(10, new[] { 0f, 0f }).Sum() == 10, W, "a zero area splits evenly and adds up");
            Check(TrailEditRules.SplitPaid(-5, new[] { 1f }).Sum() == 0, W, "negative paid reads 0");
        }

        // ------------------------------------------------------------------ MB-C the two 1.0.5 saves

        private static void Saves()
        {
            const string W = "MB-C";
            foreach ((string set, int expectRuns) in new[] { ("corwen-1.0.5", 11), ("torture-1.0.5", 21) })
            {
                string source = set.StartsWith("corwen") ? "corwen" : "torture";
                List<RunShape> runs = Corpus.Realized(Data(set + ".rings"), source);
                Dictionary<string, Corpus.SavedRun> meta = Corpus.SavedMeta(Data(set + ".tsv"), set);
                Check(runs.Count == expectRuns, W, $"{set}: {runs.Count} runs (expected {expectRuns})");
                long paid = 0, carried = 0, refunded = 0;
                var classes = new Dictionary<ConvertClass, int>();
                foreach (RunShape s in runs)
                {
                    meta.TryGetValue(s.Id, out Corpus.SavedRun m);
                    int kind = KindOf(s.Kind);
                    if (m != null && m.Prefab != null)
                        kind = m.Prefab.Contains("CatTrack") ? (int)RunKind.CatTrack : m.Prefab.Contains("Natural") ? (int)RunKind.Natural
                            : m.Prefab.Contains("Night") ? (int)RunKind.Night : m.Prefab.Contains("Snow") ? (int)RunKind.Snowmaking : (int)RunKind.Groomed;
                    OldRun old = Old(s, m?.Paid ?? 0, 0, kind);
                    old.BindingFlags = (byte)(m?.Flags ?? 0);
                    ConvertPlan p = TrailConvertRules.Plan(old, HeightOf(s));
                    Check(p.Class != ConvertClass.None, W, $"{set}/{s.Id}: planned");
                    classes[p.Class] = classes.TryGetValue(p.Class, out int c) ? c + 1 : 1;
                    paid += old.PaidAmount;
                    carried += PaidOf(p);
                    refunded += p.Refund;
                    if (kind == (int)RunKind.CatTrack && p.Trails.Count > 0)
                        Check(p.Trails.All(t => (t.Flags & TrailRules.FlagTwoWay) != 0), W, $"{set}/{s.Id}: cat track trails are two-way");
                    if (s_Table)
                        Console.WriteLine($"  {set} {s.Id,-22} {kind} paid {old.PaidAmount,6} -> {ClassName(p.Class),-8} trails {p.Trails.Count} {p.Why} {p.Detail}");
                }
                Check(carried + refunded == paid, W, $"{set}: money conserved: paid {paid} = carried {carried} + refunded {refunded}");
                Console.WriteLine($"  MB-C {set}: " + string.Join(", ", classes.OrderBy(k => k.Key).Select(k => $"{ClassName(k.Key)} {k.Value}")) +
                                  $"; paid {paid}, carried {carried}, refunded at Keep {refunded}");
            }
        }

        // ------------------------------------------------------------------ MB-D determinism

        private static void Determinism()
        {
            const string W = "MB-D";
            foreach (string id in new[] { "y-run-50-40", "snake-45", "blob-500x400", "glade-1" })
            {
                RunShape s = Syn(id);
                ConvertPlan a = TrailConvertRules.Plan(Old(s), HeightOf(s)), b = TrailConvertRules.Plan(Old(s), HeightOf(s));
                bool same = a.Class == b.Class && a.Trails.Count == b.Trails.Count;
                for (int i = 0; same && i < a.Trails.Count; i++)
                {
                    ConvertTrail x = a.Trails[i], y = b.Trails[i];
                    same = x.Paid == y.Paid && x.Flags == y.Flags && x.AreaM2 == y.AreaM2;
                    if (same && x.Shape != null)
                        same = x.Shape.Count == y.Shape.Count && x.Shape.Pos.SequenceEqual(y.Shape.Pos) && x.Shape.Width.SequenceEqual(y.Shape.Width);
                }
                Check(same, W, $"{id}: a second plan is identical");
            }
        }
    }
}
