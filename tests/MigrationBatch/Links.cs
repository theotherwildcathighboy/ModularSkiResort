// MB-LK: the served rule's run-link graph (LiftServedRule.RunLinks) on the converted Corwen and torture 1.0.5 layouts, as the hub's Stats
// rebuild and the attractiveness recompute build it from the trail rows (TrailRunSource rings, heights from the run's own terrain). Checks:
//   * the graph equals the brute-force reference bit for bit (links, every contact, the walk graph of every cat track);
//   * a Build on the same arrays, or on fresh copies of the same values (RunSourceRules.KeepSame), is a reuse (no pair tested);
//   * MB-LK-PEER / MB-LK-MEMO: answers from the peer's and the pair memo equal a fresh Build;
//   * MB-LK-ADOPT: the Stats load warm-up. Answers a worker's graph hands over (RunLinks.Adopt) make the rebuild's Build test no pair, same graph;
//   * the time of one Build (printed; the bound is loose, a host is not the game).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SkiResortMod.Systems;
using TrailSpikes;
using Unity.Mathematics;

namespace MigrationBatch
{
    internal static partial class Program
    {
        private static void RunLinkSaves()
        {
            const string W = "MB-LK";
            foreach (string set in new[] { "corwen-1.0.5", "torture-1.0.5" })
            {
                string source = set.StartsWith("corwen") ? "corwen" : "torture";
                List<RunShape> shapes = Corpus.Realized(Data(set + ".rings"), source);
                Dictionary<string, Corpus.SavedRun> meta = Corpus.SavedMeta(Data(set + ".tsv"), set);
                var outlines = new List<float2[]>();
                var heights = new List<float[]>();
                var areas = new List<int>();
                int nodes = 0, maxNodes = 0, bowls = 0, tracks = 0;
                var trackRuns = new List<bool>();
                foreach (RunShape s in shapes)
                {
                    meta.TryGetValue(s.Id, out Corpus.SavedRun m);
                    int kind = KindOf(s.Kind);
                    if (m != null && m.Prefab != null)
                        kind = m.Prefab.Contains("CatTrack") ? (int)RunKind.CatTrack : m.Prefab.Contains("Natural") ? (int)RunKind.Natural
                            : m.Prefab.Contains("Night") ? (int)RunKind.Night : m.Prefab.Contains("Snow") ? (int)RunKind.Snowmaking : (int)RunKind.Groomed;
                    Func<float2, float> h = HeightOf(s);
                    ConvertPlan p = TrailConvertRules.Plan(Old(s, m?.Paid ?? 0, 0, kind), h);
                    foreach (ConvertTrail t in p.Trails)
                    {
                        float2[] ring;
                        if (t.Kind == TrailRules.TrailBowl)
                        {
                            List<float2[]> loops = t.Mask != null ? CoverageRules.Outline(CoverageRules.Grid(t.Mask)) : null;
                            ring = loops != null && loops.Count > 0 ? loops[0] : null;
                            bowls++;
                        }
                        else
                            ring = t.Shape != null ? RunSourceRules.TrailRing(t.Shape) : null;
                        if (ring == null)
                            continue;
                        var y = new float[ring.Length];
                        for (int k = 0; k < ring.Length; k++)
                            y[k] = h(ring[k]);
                        outlines.Add(ring);
                        heights.Add(y);
                        areas.Add(0);
                        bool track = t.Kind == TrailRules.TrailCatTrack;
                        trackRuns.Add(track);
                        if (track)
                            tracks++;
                        nodes += ring.Length;
                        maxNodes = Math.Max(maxNodes, ring.Length);
                    }
                }
                Check(outlines.Count > 0, W, $"{set}: no trail rings");
                if (outlines.Count == 0)
                    continue;

                var links = new LiftServedRule.RunLinks();
                var sw = Stopwatch.StartNew();
                bool rebuilt = links.Build(outlines, heights, areas);
                double firstMs = sw.Elapsed.TotalMilliseconds;
                // the steady cost: the best of five fresh graphs (the JIT is warm now; the host may run other jobs)
                double ms = double.MaxValue;
                for (int rep = 0; rep < 5; rep++)
                {
                    var timed = new LiftServedRule.RunLinks();
                    sw.Restart();
                    timed.Build(outlines, heights, areas);
                    ms = Math.Min(ms, sw.Elapsed.TotalMilliseconds);
                }
                Check(rebuilt, W, $"{set}: the first Build computes the graph");

                // the brute-force reference: the same graph without any pruning
                var reference = new LiftServedRule.RunLinks { BruteForce = true };
                double bruteMs = double.MaxValue;
                for (int rep = 0; rep < 3; rep++)
                {
                    reference = new LiftServedRule.RunLinks { BruteForce = true };
                    sw.Restart();
                    reference.Build(outlines, heights, areas);
                    bruteMs = Math.Min(bruteMs, sw.Elapsed.TotalMilliseconds);
                }
                Check(SameGraph(links, reference, outlines.Count, out string diff), W, $"{set}: the pruned graph differs from the brute-force one: {diff}");
                for (int r = 0; r < outlines.Count; r++)
                {
                    if (!trackRuns[r])
                        continue;
                    links.EnsureWalk(r);
                    reference.EnsureWalk(r);
                }
                Check(SameWalks(links, reference, outlines.Count, out string wdiff), W, $"{set}: a cat track's walk graph differs from the brute-force one: {wdiff}");

                // a Build on the same arrays is a reuse
                int before = links.Rebuilds;
                bool again = links.Build(outlines, heights, areas);
                Check(!again && links.Rebuilds == before, W, $"{set}: a Build on the same arrays tested pairs again");

                // a rename (any trail change that leaves the rings): TrailRunSource computes fresh arrays with the same values, keeps the
                // old ones (RunSourceRules.KeepSame), so the graph is kept
                var kept = new List<float2[]>();
                var keptY = new List<float[]>();
                for (int r = 0; r < outlines.Count; r++)
                {
                    kept.Add(RunSourceRules.KeepSame(outlines[r], (float2[])outlines[r].Clone()));
                    keptY.Add(RunSourceRules.KeepSame(heights[r], (float[])heights[r].Clone()));
                }
                again = links.Build(kept, keptY, areas);
                Check(!again && links.Rebuilds == before, W, $"{set}: fresh copies of unchanged rings rebuilt the graph (a rename would cost a full Build)");
                // one trail moved by 2 m: its ring is new, the graph is rebuilt and equals a fresh brute-force graph
                int moved = outlines.Count - 1;
                var shifted = (float2[])outlines[moved].Clone();
                for (int k = 0; k < shifted.Length; k++)
                    shifted[k] += new float2(2f, 0f);
                kept[moved] = RunSourceRules.KeepSame(outlines[moved], shifted);
                Check(ReferenceEquals(kept[moved], shifted), W, $"{set}: a moved ring kept its old array");
                int fullTested = links.PairsTested + links.PairsReused;
                again = links.Build(kept, keptY, areas);
                var reference2 = new LiftServedRule.RunLinks { BruteForce = true };
                reference2.Build(kept, keptY, areas);
                string mdiff = "not rebuilt";
                Check(again && SameGraph(links, reference2, kept.Count, out mdiff), W,
                      $"{set}: after a moved trail the graph was not rebuilt or differs from the brute-force one: {mdiff}");
                // MB-LK-MEMO: the pair memo. The moved trail's pairs are tested again, every other pair takes the last Build's answer, and
                // the graph (links, every contact, the walks) equals a fresh Build's; each trail moved in turn, timed against a fresh Build.
                Check(links.PairsReused > 0 && links.PairsTested < fullTested, "MB-LK-MEMO",
                      $"{set}: one moved trail tested {links.PairsTested} pair(s) and reused {links.PairsReused} of {fullTested}");
                double editMs = 0.0, editWorst = 0.0, freshMs = 0.0;
                int editTested = 0, memoBad = 0;
                for (int r = 0; r < kept.Count; r++)
                {
                    var nudged = (float2[])kept[r].Clone();
                    for (int k = 0; k < nudged.Length; k++)
                        nudged[k] += new float2(0f, 1.5f);
                    kept[r] = nudged;
                    sw.Restart();
                    links.Build(kept, keptY, areas);
                    double one = sw.Elapsed.TotalMilliseconds;
                    editMs += one;
                    editWorst = Math.Max(editWorst, one);
                    editTested += links.PairsTested;
                    var fresh = new LiftServedRule.RunLinks();
                    sw.Restart();
                    fresh.Build(kept, keptY, areas);
                    freshMs += sw.Elapsed.TotalMilliseconds;
                    if (!SameGraph(links, fresh, kept.Count, out string ediff))
                    {
                        memoBad++;
                        Console.WriteLine($"  MB-LK-MEMO {set}: trail {r} moved: {ediff}");
                        continue;
                    }
                    for (int t = 0; t < kept.Count; t++)
                    {
                        if (!trackRuns[t])
                            continue;
                        links.EnsureWalk(t);
                        fresh.EnsureWalk(t);
                    }
                    if (!SameWalks(links, fresh, kept.Count, out string wd))
                    {
                        memoBad++;
                        Console.WriteLine($"  MB-LK-MEMO {set}: trail {r} moved, walks: {wd}");
                    }
                }
                Check(memoBad == 0, "MB-LK-MEMO", $"{set}: {memoBad} of {kept.Count} edit Build(s) differ from a fresh Build");

                // MB-LK-PEER: the score's graph and the hub's graph read the same catalog arrays over other run sets, orders and area ids. The
                // second graph (every run but the first under another area id, the first kept as an unbound row) tests no pair the peer's last
                // Build answered, and equals a fresh Build bit for bit (links, contacts, the walks of the cat tracks).
                var score = new LiftServedRule.RunLinks();
                score.Build(kept, keptY, areas);
                var hub = new LiftServedRule.RunLinks { Peer = score };
                score.Peer = hub;
                var hubOut = new List<float2[]>();
                var hubY = new List<float[]>();
                var hubAreas = new List<int>();
                var hubTracks = new List<bool>();
                for (int r = 1; r < kept.Count; r++)
                {
                    if (r == kept.Count / 2)
                    {
                        hubOut.Add(kept[0]);   // an unbound row: never linked, never tested
                        hubY.Add(keptY[0]);
                        hubAreas.Add(-1);
                        hubTracks.Add(trackRuns[0]);
                    }
                    hubOut.Add(kept[r]);
                    hubY.Add(keptY[r]);
                    hubAreas.Add(7);
                    hubTracks.Add(trackRuns[r]);
                }
                hub.Build(hubOut, hubY, hubAreas);
                var hubFresh = new LiftServedRule.RunLinks();
                hubFresh.Build(hubOut, hubY, hubAreas);
                for (int t = 0; t < hubOut.Count; t++)
                {
                    if (!hubTracks[t])
                        continue;
                    hub.EnsureWalk(t);
                    hubFresh.EnsureWalk(t);
                }
                string pdiff = null, pwdiff = null;
                bool peerSame = SameGraph(hub, hubFresh, hubOut.Count, out pdiff) && SameWalks(hub, hubFresh, hubOut.Count, out pwdiff);
                Check(hub.PairsTested == 0 && hub.PairsFromPeer > 0 && hub.PairsFromPeer == hub.PairsReused && peerSame, "MB-LK-PEER",
                      $"{set}: the hub's graph tested {hub.PairsTested} pair(s), took {hub.PairsFromPeer} of {hub.PairsReused} from the peer; " +
                      $"same as a fresh Build: {peerSame} {pdiff}{pwdiff}");
                Console.WriteLine($"  MB-LK-PEER {set}: {hub.PairsFromPeer} pair(s) from the peer's memo, {hub.LinkCount} link(s), equal to a fresh Build");

                // MB-LK-ADOPT: the worker's areas differ from the rebuild's (sign groups, the unbound row in one too): a superset of its pairs
                var warmAreas = new List<int>();
                for (int r = 0; r < hubOut.Count; r++)
                    warmAreas.Add(0);
                var warm = new LiftServedRule.RunLinks();
                System.Threading.Tasks.Task.Run(() => warm.Build(hubOut, hubY, warmAreas)).Wait();
                var stats = new LiftServedRule.RunLinks();
                int taken = stats.Adopt(warm);
                stats.Build(hubOut, hubY, hubAreas);
                for (int t = 0; t < hubOut.Count; t++)
                    if (hubTracks[t])
                        stats.EnsureWalk(t);
                string adiff = null, awdiff = null;
                bool adoptSame = SameGraph(stats, hubFresh, hubOut.Count, out adiff) && SameWalks(stats, hubFresh, hubOut.Count, out awdiff);
                Check(stats.PairsTested == 0 && stats.PairsReused > 0 && taken >= stats.PairsReused && adoptSame, "MB-LK-ADOPT",
                      $"{set}: after taking {taken} answer(s) from the worker's graph the Build tested {stats.PairsTested} pair(s), answered " +
                      $"{stats.PairsReused}; same as a fresh Build: {adoptSame} {adiff}{awdiff}");
                // the Build kept the answers it asked; a second Adopt takes back only the ones it did not (the unbound row's pairs)
                int again2 = stats.Adopt(warm);
                Check(again2 == taken - stats.PairsReused && stats.Adopt(warm) == 0 && stats.Adopt(stats) == 0 && stats.Adopt(null) == 0, "MB-LK-ADOPT",
                      $"{set}: a second Adopt takes the {taken - stats.PairsReused} answer(s) the Build did not ask ({again2}), a third, its own graph and none nothing");
                Console.WriteLine($"  MB-LK-ADOPT {set}: the worker tested {warm.PairsTested} pair(s); the rebuild's graph took {taken}, tested " +
                                  $"{stats.PairsTested}, answered {stats.PairsReused}, {stats.LinkCount} link(s), equal to a fresh Build");
                Console.WriteLine($"  MB-LK-MEMO {set}: one trail moved, the Build with the pair memo {editMs / kept.Count:F2} ms (worst {editWorst:F2} ms, " +
                                  $"{editTested / (float)kept.Count:F1} of {fullTested} pair(s) tested) vs a fresh Build {freshMs / kept.Count:F2} ms");
                Console.WriteLine($"  MB-LK {set}: {outlines.Count} trail ring(s) ({bowls} bowl(s), {tracks} cat track(s)), {nodes} nodes (largest {maxNodes}), " +
                                  $"{links.LinkCount} link(s); Build {ms:F1} ms (first {firstMs:F1} ms with the JIT), brute force {bruteMs:F1} ms");
                // Ratio first: both timings scale with the machine. The 5 ms floor alone failed on a slow CI runner (torture: 5.7 vs brute
                // 18.8 ms, 2026-12-07) where the pruning still paid 3.3x. Pass when the pruning wins at least 2x, or the Build is under 5 ms.
                Check(ms <= Math.Max(5.0, bruteMs * 0.5), W, $"{set}: one Build took {ms:F1} ms (brute force {bruteMs:F1} ms): the pruning does not pay");
            }
        }

        private static bool SameGraph(LiftServedRule.RunLinks a, LiftServedRule.RunLinks b, int n, out string diff)
        {
            diff = null;
            if (a.LinkCount != b.LinkCount)
            {
                diff = $"links {a.LinkCount} vs {b.LinkCount}";
                return false;
            }
            for (int run = 0; run < n; run++)
            {
                a.NeighboursOf(run, out int fa, out int ca);
                b.NeighboursOf(run, out int fb, out int cb);
                if (ca != cb)
                {
                    diff = $"run {run}: {ca} vs {cb} neighbors";
                    return false;
                }
                for (int k = 0; k < ca; k++)
                {
                    if (a.Neighbour(fa + k) != b.Neighbour(fb + k))
                    {
                        diff = $"run {run}: neighbor {k} {a.Neighbour(fa + k)} vs {b.Neighbour(fb + k)}";
                        return false;
                    }
                    a.ContactsOf(fa + k, out int qa, out int na);
                    b.ContactsOf(fb + k, out int qb, out int nb);
                    if (na != nb)
                    {
                        diff = $"run {run} -> {a.Neighbour(fa + k)}: {na} vs {nb} contacts";
                        return false;
                    }
                    for (int q = 0; q < na; q++)
                    {
                        LiftServedRule.Contact x = a.ContactAt(qa + q), y = b.ContactAt(qb + q);
                        if (x.FromNode != y.FromNode || x.FromNode2 != y.FromNode2 || x.ToNode != y.ToNode || x.ToNode2 != y.ToNode2 ||
                            BitConverter.SingleToInt32Bits(x.FromY) != BitConverter.SingleToInt32Bits(y.FromY) ||
                            BitConverter.SingleToInt32Bits(x.ToY) != BitConverter.SingleToInt32Bits(y.ToY))
                        {
                            diff = $"run {run} -> {a.Neighbour(fa + k)} contact {q}: ({x.FromNode},{x.FromNode2})->({x.ToNode},{x.ToNode2}) y {x.FromY}/{x.ToY} vs " +
                                   $"({y.FromNode},{y.FromNode2})->({y.ToNode},{y.ToNode2}) y {y.FromY}/{y.ToY}";
                            return false;
                        }
                    }
                }
            }
            return true;
        }

        private static bool SameWalks(LiftServedRule.RunLinks a, LiftServedRule.RunLinks b, int n, out string diff)
        {
            diff = null;
            for (int run = 0; run < n; run++)
            {
                if (!a.WalkBuiltFor(run) && !b.WalkBuiltFor(run))
                    continue;
                int m = a.NodeCountOf(run);
                for (int node = 0; node < m; node++)
                {
                    a.WalkOf(run, node, out int fa, out int ca);
                    b.WalkOf(run, node, out int fb, out int cb);
                    if (ca != cb)
                    {
                        diff = $"run {run} node {node}: {ca} vs {cb} walk neighbors";
                        return false;
                    }
                    for (int k = 0; k < ca; k++)
                        if (a.WalkAt(fa + k) != b.WalkAt(fb + k))
                        {
                            diff = $"run {run} node {node}: walk neighbor {k} {a.WalkAt(fa + k)} vs {b.WalkAt(fb + k)}";
                            return false;
                        }
                }
            }
            return true;
        }
    }
}
