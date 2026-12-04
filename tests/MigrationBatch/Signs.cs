// MB-SG (1.1 wave 4): the trail signs on the converted Corwen and torture 1.0.5 layouts. The wave-3 game slot planned 313 spots on
// converted Corwen (North American) and stood 9, all boards: 0 signposts. Each saved run is planned as in MB-RG (TrailConvertRules.Plan,
// downhill spines; bowls carry no signs), then TrailSignRules.Plan runs on the trails as TrailSignSystem feeds it (shape, kind, flags,
// the converted band). The fixtures hold no lift stations, so the lift tops are SYNTHETIC: one top at each cluster of trail starts in the
// highest band of the layout (the converted runs start where the old ones did, below a lift top), the mirror of MB-RG's valley bases.
// Checks: the converted layout gets signposts at its decision points; every signpost stands beside a trail it belongs to.
// MB-JS (T324): the junction gantries on the same layouts (names off and on), clear of trails, stations and each other; the plan cost.

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using TrailSpikes;
using Unity.Mathematics;

namespace MigrationBatch
{
    internal static partial class Program
    {
        private const float TopBandM = 25f, TopMergeM = 120f;

        private static void SignsOnConverted()
        {
            const string W = "MB-SG";
            // TrailSignRules mirrors the skiers' constants (it stays free of the carrier and graph files): they must stay equal
            Check(TrailSignRules.LooseJoinM == SkiRunGraphRules.JoinMarginM, W, "LooseJoinM == SkiRunGraphRules.JoinMarginM");
            Check(TrailSignRules.TopReachM == SkiCarrierRules.GlideMaxM, W, "TopReachM == SkiCarrierRules.GlideMaxM");
            Check(TrailSignRules.TopMinRunM == SkiCarrierRules.MinRunM, W, "TopMinRunM == SkiCarrierRules.MinRunM");
            foreach (string set in new[] { "corwen-1.0.5", "torture-1.0.5" })
            {
                string source = set.StartsWith("corwen") ? "corwen" : "torture";
                List<RunShape> shapes = Corpus.Realized(Data(set + ".rings"), source);
                Dictionary<string, Corpus.SavedRun> meta = Corpus.SavedMeta(Data(set + ".tsv"), set);
                var trails = new List<SignTrail>();
                var starts = new List<float3>();
                foreach (RunShape s in shapes)
                {
                    meta.TryGetValue(s.Id, out Corpus.SavedRun m);
                    int kind = KindOf(s.Kind);
                    if (m != null && m.Prefab != null)
                        kind = m.Prefab.Contains("CatTrack") ? (int)RunKind.CatTrack : m.Prefab.Contains("Natural") ? (int)RunKind.Natural
                            : m.Prefab.Contains("Night") ? (int)RunKind.Night : m.Prefab.Contains("Snow") ? (int)RunKind.Snowmaking : (int)RunKind.Groomed;
                    Func<float2, float> h = HeightOf(s);
                    ConvertPlan p = TrailConvertRules.Plan(Old(s, m?.Paid ?? 0, 2, kind), h);
                    foreach (ConvertTrail t in p.Trails)
                    {
                        if (t.Kind == TrailRules.TrailBowl || t.Shape == null || t.Shape.Count < 2)
                            continue;
                        trails.Add(new SignTrail { Shape = t.Shape, Kind = t.Kind, Flags = t.Flags, Band = 2, GradePct = 20f });
                        starts.Add(new float3(t.Shape.Pos[0], h(t.Shape.Pos[0])));
                    }
                }
                Check(trails.Count > 0, W, $"{set}: no trails");
                if (trails.Count == 0)
                    continue;
                // synthetic lift tops: the starts in the top band of the layout, merged within TopMergeM, each a few meters above its start
                float highest = starts.Max(x => x.z);
                var tops = new List<float2>();
                foreach (float3 st in starts.OrderByDescending(x => x.z))
                {
                    if (st.z < highest - TopBandM || tops.Any(t => math.distance(t, st.xy) <= TopMergeM))
                        continue;
                    tops.Add(st.xy + new float2(0f, 15f));
                }
                var js = new List<TrailJunction>();
                TrailEditRules.FindJunctions(trails.Select(t => t.Shape).ToList(), js);
                string jText = string.Join(", ", js.GroupBy(j => j.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
                var spots = new List<SignSpot>();
                TrailSignRules.Plan(trails, tops, tops, GradeScheme.NorthAmerican, spots);
                int posts = spots.Count(x => x.Kind == SignKind.Signpost), boards = spots.Count(x => x.Kind == SignKind.Board);
                int marks = spots.Count(x => x.Kind == SignKind.Difficulty), poles = spots.Count(x => x.Kind == SignKind.Pole);
                var noTops = new List<SignSpot>();
                TrailSignRules.Plan(trails, tops, null, GradeScheme.NorthAmerican, noTops);
                int loosePosts = noTops.Count(x => x.Kind == SignKind.Signpost);
                Console.WriteLine($"  MB-SG {set}: {trails.Count} trails, {tops.Count} synthetic lift tops; exact junctions (HoldM) {js.Count} [{jText}]; " +
                                  $"spots {spots.Count}: signposts {posts}, boards {boards}, markers {marks}, poles {poles}; " +
                                  $"without lift tops (loose junctions only) {loosePosts} signpost(s) of {noTops.Count} spots");
                Check(posts > 0, W, $"{set}: no signpost on the converted layout (the wave-3 slot finding)");
                foreach (SignSpot sp in spots.Where(x => x.Kind == SignKind.Signpost))
                {
                    TrailShape own = trails[sp.Trail].Shape;
                    float d = TrailRules.DistanceToSpine(own, sp.Pos, out float _, out float _);
                    float maxW = own.Width.Take(own.Count).Max();
                    bool byTop = tops.Any(t => math.abs(math.distance(t, sp.Pos) - TrailSignRules.SignpostAheadM) < 0.5f);
                    bool byWall = d <= 0.5f * maxW + TrailSignRules.WallOffsetM + 1f;
                    bool ahead = math.distance(sp.Pos, own.Pos[0]) <= TrailSignRules.SignpostAheadM + 0.5f * maxW + TrailSignRules.WallOffsetM + 1f;
                    Check(byTop || byWall || ahead, W, $"{set}: a signpost of trail {sp.Trail} stands {d:F1} m from its spine and not by a lift top");
                }
                JunctionsOnConverted(set, trails, tops);
            }
        }

        /// <summary>MB-JS (1.1 T324): the junction gantries on the same layouts, names off (stubs) and on (synthetic names), and the plan
        /// cost (T7 plan + junction plan, as TrailSignSystem.Replan runs them; best of 3, warm). Every gantry stands clear of the trails
        /// (posts FootMarginM outside), of the stations and of the other gantries.</summary>
        private static void JunctionsOnConverted(string set, List<SignTrail> trails, List<float2> tops)
        {
            const string W = "MB-JS";
            Check(JunctionSignRules.LiftReachM == SkiRunGraphRules.BottomReachM, W, "LiftReachM == SkiRunGraphRules.BottomReachM");
            var names = trails.Select((_, i) => i % 3 == 0 ? $"Long Winding Trail Number {i}" : $"Run {i}").ToList();
            foreach (bool on in new[] { false, true })
            {
                var spots = new List<SignSpot>();
                var report = new SignPlanOut();
                var j = new JunctionPlanOut();
                double best = double.MaxValue, bestJ = double.MaxValue;
                for (int r = 0; r < 3; r++)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    TrailSignRules.Plan(trails, tops, tops, null, GradeScheme.NorthAmerican, spots, report);
                    long t7 = sw.ElapsedTicks;
                    JunctionSignRules.Plan(trails, report.Decisions, null, null, tops, GradeScheme.NorthAmerican, on, on ? names : null, null, true, true, j);
                    JunctionSignRules.DropReplaced(spots, j);
                    best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                    bestJ = Math.Min(bestJ, (sw.ElapsedTicks - t7) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                }
                int blades = j.Gantries.Sum(g => g.Front.Count + g.Back.Count);
                var parts = new List<SignPart>();
                foreach (GantryPlan g in j.Gantries)
                    JunctionSignRules.Parts(g, 0f, parts);
                string kinds = string.Join(", ", j.Gantries.GroupBy(g => $"{g.Kind}/{g.Width}").OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
                Console.WriteLine($"  MB-JS {set} names {(on ? "on" : "off")}: {report.Decisions.Count} decision point(s) -> {j.Gantries.Count} gantr(ies) " +
                                  $"[{kinds}], {blades} blade(s), {parts.Count} prop(s); {j.FewRows} under 2 rows, {j.NoSpot} no spot, {j.Paired} paired, " +
                                  $"{j.RowsDropped} row(s) dropped; signposts left {spots.Count(x => x.Kind == SignKind.Signpost)}; " +
                                  $"plan {best:F2} ms (junction part {bestJ:F2} ms, best of 3); no spot at: " +
                                  string.Join("; ", j.Unplaced.Select(u => report.Decisions[u - 1]).Select(d => $"{(d.Top ? "top" : d.Approach >= 0 ? "fork" : "start")} ({d.Pos.x:F0}, {d.Pos.y:F0}) {d.Exits.Count} exits")));
                Check(j.Gantries.Count > 0, W, $"{set}: no gantry on the converted layout");
                Check(j.Gantries.Count + j.NoSpot + j.FewRows >= report.Decisions.Count, W, $"{set}: every decision point has an outcome");
                Check(on || j.Gantries.All(g => g.Width == 9 && g.Kind == GantryKind.G18), W, $"{set}: names off = stubs on Gantry18");
                // two lift tops here found no spot below the station (wide trails cover the snow) until the exit-wall search: keep it so
                Check(j.NoSpot == 0, W, $"{set}: {j.NoSpot} decision point(s) with no clear gantry spot");
                foreach (GantryPlan g in j.Gantries)
                {
                    JunctionSignRules.Posts(g, out float2 a, out float2 b);
                    foreach (float2 p in new[] { g.Pos, a, b })
                    {
                        int hit = trails.FindIndex(t => t.Shape != null && TrailSignRules.Signed(t.Kind) && TrailRules.Hits(t.Shape, p, JunctionSignRules.FootMarginM - 0.01f, out _));
                        Check(hit < 0, W, $"{set}: gantry at {g.Pos} stands in trail {hit}");
                        Check(tops.All(s => math.distance(s, p) >= JunctionSignRules.GantryStationClearM - 0.01f), W, $"{set}: gantry at {g.Pos} by a station");
                    }
                    Check(g.Front.Count <= JunctionSignRules.StackMax && g.Back.Count <= JunctionSignRules.StackMax, W, $"{set}: a face over StackMax");
                    Check(j.Gantries.All(o => ReferenceEquals(o, g) || math.distance(o.Pos, g.Pos) >= JunctionSignRules.GantrySpacingM - 0.01f), W,
                        $"{set}: two gantries closer than GantrySpacingM at {g.Pos}");
                }
                Check(spots.Count(x => x.Kind == SignKind.Signpost && x.Decision > 0 && j.Signed.Contains(x.Decision)) == 0, W,
                    $"{set}: a signpost stands where a gantry does");
            }
        }
    }
}
