// The conversion joins a planned trail's loose end onto a trail its corridor touches (TrailConvertRules.JoinLooseEnds,
// TrailEditRules.JoinLooseEnd). Cases MB-JE1..MB-JE4: the rule on synthetic plans, then the Corwen 1.0.5 save; MB-JE4: after the
// conversion the hub's Connect button (TrailJoinRules.LooseEnds, one rule with it) finds nothing left to join. MB-JE5: the same trails with
// both ends pulled back (every end loose): LooseEnds with the box skip equals the full scan bit for bit, and costs less.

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
        private static ConvertPlan PlanOf(params TrailShape[] shapes)
        {
            var p = new ConvertPlan { Class = shapes.Length > 1 ? ConvertClass.Network : ConvertClass.Corridor };
            foreach (TrailShape s in shapes)
                p.Trails.Add(new ConvertTrail { Shape = s, Kind = TrailRules.TrailGroomed, AreaM2 = TrailRules.AreaM2(s), Paid = 1000 });
            return p;
        }

        private static bool OnSpine(float2 p, TrailShape host) => TrailRules.DistanceToSpine(host, p, out float _, out float _) <= TrailEditRules.HoldM;

        // MB-JE1: within the touch reach the loose start bends onto the host, 1 m beyond it does not; the rest of the trail stays
        private static void JoinEndsSynthetic()
        {
            const string W = "MB-JE1";
            TrailShape track = TrailRules.Line(new float2(-400f, 0f), new float2(400f, 0f), 12f);   // a cat track along x
            float reach = TrailEditRules.TouchReachM(12f, 60f);
            TrailShape near = TrailRules.Line(new float2(0f, -(reach - 0.5f)), new float2(0f, -600f), 60f);   // a 60 m run below it
            TrailShape far = TrailRules.Line(new float2(200f, -(reach + 1f)), new float2(200f, -600f), 60f);
            var plans = new List<ConvertPlan> { PlanOf(track), PlanOf(near), PlanOf(far) };
            TrailShape before = TrailEditRules.Copy(near);
            int joined = TrailConvertRules.JoinLooseEnds(plans, null);
            TrailShape j = plans[1].Trails[0].Shape, f = plans[2].Trails[0].Shape;
            Check(joined == 1 && OnSpine(j.Pos[0], track) && math.all(f.Pos[0] == far.Pos[0]), W,
                  $"a start {reach - 0.5f:F1} m from the track's spine joins it, {reach + 1f:F1} m does not (joined {joined})");
            float bend = TrailEditRules.BendLengthM(reach - 0.5f, TrailRules.LengthM(before));
            bool kept = true;
            float[] arc = TrailRules.Arc(before.Pos);
            for (int i = 0; i < before.Count; i++)
                if (arc[i] > bend + 1f)
                    kept &= j.Pos.Contains(before.Pos[i]);
            Check(kept && math.abs(plans[1].Trails[0].AreaM2 - TrailRules.AreaM2(j)) <= 1f, W,
                  $"past the {bend:F0} m bend the trail is as fitted; its area follows the new shape");
            var junctions = new List<TrailJunction>();
            TrailEditRules.FindJunctions(new List<TrailShape> { track, j }, junctions);
            Check(junctions.Any(x => x.Kind == JunctionKind.Split && x.From == 1 && x.To == 0), W, "the joined start is a branch off the track (Split)");

            // a run that crosses the track and ends 20 m past it is not folded back; a sibling of the same run is no host; a held end stays
            TrailShape across = TrailRules.Line(new float2(100f, -300f), new float2(100f, 20f), 30f);
            var cross = new List<ConvertPlan> { PlanOf(track), PlanOf(across) };
            Check(TrailConvertRules.JoinLooseEnds(cross, null) == 0, "MB-JE2a", "an end past a track it crossed stays where it was (no fold)");
            TrailShape trunk = TrailRules.Line(new float2(0f, 0f), new float2(0f, -500f), 40f);
            TrailShape arm = TrailRules.Line(new float2(40f, -100f), new float2(300f, -400f), 30f);
            var own = new List<ConvertPlan> { PlanOf(trunk, arm) };
            Check(TrailConvertRules.JoinLooseEnds(own, null) == 0, "MB-JE2b", "a trail of the same old run is never the host (its own network)");
            TrailShape branch = TrailRules.Line(new float2(0f, -200f), new float2(-300f, -450f), 30f);   // starts on the trunk's spine
            TrailShape other = TrailRules.Line(new float2(20f, -170f), new float2(400f, -170f), 30f);   // another run, 36 m ahead of that start
            var anchored = new List<ConvertPlan> { PlanOf(trunk, branch), PlanOf(other) };
            Check(TrailEditRules.JoinLooseEnd(branch, true, new List<TrailShape> { other }, -1, out SnapPoint _) != null &&
                  TrailConvertRules.JoinLooseEnds(anchored, null) >= 0 &&
                  math.all(anchored[0].Trails[1].Shape.Pos[0] == branch.Pos[0]), "MB-JE2e", "a branch start on its own trunk stays anchored there");
            TrailShape held = TrailRules.Line(new float2(50f, 0f), new float2(50f, -400f), 30f);
            var heldPlans = new List<ConvertPlan> { PlanOf(track), PlanOf(held) };
            Check(TrailConvertRules.JoinLooseEnds(heldPlans, null) == 0 && math.all(heldPlans[1].Trails[0].Shape.Pos[0] == held.Pos[0]), "MB-JE2c",
                  "an end already on a trail is held and stays");
            TrailShape run = TrailRules.Line(new float2(0f, 0f), new float2(0f, -500f), 40f);
            TrailShape catTrack = TrailRules.Line(new float2(30f, -100f), new float2(400f, -100f), 12f);   // starts 30 m beside the run's spine
            var tracks = new List<ConvertPlan> { PlanOf(run), PlanOf(catTrack) };
            tracks[1].Trails[0].Kind = TrailRules.TrailCatTrack;
            Check(TrailConvertRules.JoinLooseEnds(tracks, null) == 0 && math.all(tracks[1].Trails[0].Shape.Pos[0] == catTrack.Pos[0]), "MB-JE2d",
                  "a cat track's end never moves: it stays on the ground it was graded on");
        }

        // MB-JE3: the Corwen 1.0.5 save: Lower Whistle Stop (old run 556211) starts short of Promenade (corridors 28 m apart) beside Sawmill
        // (556212, 7 m apart): its top joins Sawmill, the trail its corridor touches
        private static void JoinEndsCorwen()
        {
            const string W = "MB-JE3";
            const string set = "corwen-1.0.5";
            List<RunShape> runs = Corpus.Realized(Data(set + ".rings"), "corwen");
            Dictionary<string, Corpus.SavedRun> meta = Corpus.SavedMeta(Data(set + ".tsv"), set);
            var plans = new List<ConvertPlan>();
            var ids = new List<string>();
            long paidBefore = 0;
            foreach (RunShape s in runs)
            {
                meta.TryGetValue(s.Id, out Corpus.SavedRun m);
                int kind = KindOf(s.Kind);
                if (m != null && m.Prefab != null)
                    kind = m.Prefab.Contains("CatTrack") ? (int)RunKind.CatTrack : m.Prefab.Contains("Natural") ? (int)RunKind.Natural
                        : m.Prefab.Contains("Night") ? (int)RunKind.Night : m.Prefab.Contains("Snow") ? (int)RunKind.Snowmaking : (int)RunKind.Groomed;
                ConvertPlan p = TrailConvertRules.Plan(Old(s, m?.Paid ?? 0, 0, kind), HeightOf(s));
                plans.Add(p);
                ids.Add(s.Id);
                paidBefore += p.Trails.Sum(t => (long)t.Paid);
            }
            var starts = plans.Select(p => p.Trails.Select(t => t.Shape == null ? float2.zero : t.Shape.Pos[0]).ToList()).ToList();
            var ends = plans.Select(p => p.Trails.Select(t => t.Shape == null ? float2.zero : t.Shape.Pos[t.Shape.Count - 1]).ToList()).ToList();
            int joined = TrailConvertRules.JoinLooseEnds(plans, null);
            for (int a = 0; a < plans.Count && s_Table; a++)
                for (int t = 0; t < plans[a].Trails.Count; t++)
                {
                    TrailShape s = plans[a].Trails[t].Shape;
                    if (s == null)
                        continue;
                    for (int e = 0; e < 2; e++)
                    {
                        float2 was = e == 0 ? starts[a][t] : ends[a][t], now = e == 0 ? s.Pos[0] : s.Pos[s.Count - 1];
                        if (math.distance(was, now) < 0.01f)
                            continue;
                        int host = -1;
                        for (int b = 0; b < plans.Count && host < 0; b++)
                            if (b != a && plans[b].Trails.Any(h => h.Shape != null && h.Kind != TrailRules.TrailBowl && OnSpine(now, h.Shape)))
                                host = b;
                        Console.WriteLine($"    join {ids[a]} trail {t} {(e == 0 ? "start" : "end")} (kind {plans[a].Trails[t].Kind}, " +
                                          $"{s.Width[e == 0 ? 0 : s.Count - 1]:F0} m) moved {math.distance(was, now):F1} m onto {(host >= 0 ? ids[host] : "?")}");
                    }
                }
            int lws = ids.FindIndex(id => id.EndsWith("556211", StringComparison.Ordinal));
            bool found = lws >= 0 && plans[lws].Trails.Count > 0 && plans[lws].Trails[0].Shape != null;
            TrailShape top = found ? plans[lws].Trails[0].Shape : null;
            float moved = found ? math.distance(top.Pos[0], starts[lws][0]) : -1f;
            var hosts = new List<TrailShape>();
            for (int i = 0; i < plans.Count; i++)
                if (i != lws)
                    hosts.AddRange(plans[i].Trails.Where(t => t.Kind != TrailRules.TrailBowl && t.Shape != null).Select(t => t.Shape));
            bool onHost = found && hosts.Any(h => OnSpine(top.Pos[0], h));
            Check(found && onHost && moved > TrailEditRules.HoldM, W,
                  $"Lower Whistle Stop's top joins the trail its corridor touches (moved {moved:F1} m, on a spine {onHost}); {joined} end(s) joined in all");
            Check(plans.Sum(p => p.Trails.Sum(t => (long)t.Paid)) == paidBefore, W, "the joins change no money (paid shares as planned)");
            Console.WriteLine($"  MB-JE3 corwen-1.0.5: {joined} loose end(s) joined; Lower Whistle Stop's top moved {moved:F1} m");

            // MB-JE4: the converted trails, one group per old run (the game's m_Source): no loose end another trail could take is left,
            // so the band shows no 'stops short' row and no trail row shows Connect right after the conversion
            var shapes = new List<TrailShape>();
            var kinds = new List<byte>();
            var groups = new List<long>();
            for (int a = 0; a < plans.Count; a++)
                if (plans[a].Class != ConvertClass.Lost)
                    foreach (ConvertTrail t in plans[a].Trails)
                        if (t.Shape != null && t.Shape.Count >= 2)
                        {
                            shapes.Add(t.Shape);
                            kinds.Add((byte)t.Kind);
                            groups.Add(a);
                        }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            List<LooseJoin> left = TrailJoinRules.LooseEnds(shapes, kinds, groups, new List<float2>(), new List<float2>());
            sw.Stop();
            Console.WriteLine($"  MB-JE4 corwen-1.0.5: {shapes.Count} trails, {left.Count} joinable loose end(s) left; LooseEnds took {sw.Elapsed.TotalMilliseconds:F1} ms");
            foreach (LooseJoin l in left)
                Console.WriteLine($"    left: trail {l.Trail} (group {groups[l.Trail]}) {(l.AtStart ? "top" : "bottom")} -> trail {l.Host} {l.Snap.DistanceM:F1} m");
            Check(left.Count == 0, "MB-JE4", $"after the conversion no joinable loose end is left ({left.Count} of {shapes.Count} trails' ends)");

            // MB-JE5: both ends of every trail pulled back 4 points (about 40 m): ends loose, most within a corridor's reach of another trail
            var pulled = new List<TrailShape>();
            foreach (TrailShape t in shapes)
            {
                int cut = t.Count > 12 ? 4 : 0;
                var p = new TrailShape(t.Count - 2 * cut);
                Array.Copy(t.Pos, cut, p.Pos, 0, p.Count);
                Array.Copy(t.Width, cut, p.Width, 0, p.Count);
                Array.Copy(t.Flags, cut, p.Flags, 0, p.Count);
                pulled.Add(p);
            }
            var none = new List<float2>();
            List<LooseJoin> fast = TrailJoinRules.LooseEnds(pulled, kinds, groups, none, none);
            List<LooseJoin> full = TrailJoinRules.LooseEnds(pulled, kinds, groups, none, none, prune: false);
            double fastMs = double.MaxValue, fullMs = double.MaxValue;
            for (int rep = 0; rep < 5; rep++)
            {
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                TrailJoinRules.LooseEnds(pulled, kinds, groups, none, none);
                fastMs = Math.Min(fastMs, t0.Elapsed.TotalMilliseconds);
                t0.Restart();
                TrailJoinRules.LooseEnds(pulled, kinds, groups, none, none, prune: false);
                fullMs = Math.Min(fullMs, t0.Elapsed.TotalMilliseconds);
            }
            bool same = fast.Count == full.Count;
            for (int i = 0; same && i < fast.Count; i++)
            {
                LooseJoin a = fast[i], b = full[i];
                same = a.Trail == b.Trail && a.AtStart == b.AtStart && a.Host == b.Host && a.Snap.Kind == b.Snap.Kind && a.Snap.Pos.Equals(b.Snap.Pos) &&
                       a.Snap.DistanceM.Equals(b.Snap.DistanceM) && a.Snap.AtM.Equals(b.Snap.AtM) && a.Shape.Count == b.Shape.Count &&
                       a.Shape.Pos.SequenceEqual(b.Shape.Pos) && a.Shape.Width.SequenceEqual(b.Shape.Width) && a.Shape.Flags.SequenceEqual(b.Shape.Flags);
            }
            Console.WriteLine($"  MB-JE5 corwen-1.0.5 ends pulled back: {fast.Count} loose end(s) joinable; LooseEnds {fastMs:F2} ms with the box skip, " +
                              $"{fullMs:F2} ms scanning every trail (best of 5)");
            Check(same && fast.Count > 0, "MB-JE5", $"the box skip equals the full scan ({fast.Count} vs {full.Count} joins, every field alike: {same})");
            Check(fastMs <= fullMs, "MB-JE5", $"the box skip costs no more than the full scan ({fastMs:F2} vs {fullMs:F2} ms)");
        }
    }
}
