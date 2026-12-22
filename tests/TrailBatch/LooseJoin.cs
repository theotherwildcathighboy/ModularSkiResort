// Loose trail ends join a new trail at build time and through the hub's Connect button (TrailJoinRules: JoinsOnto, LooseEnds, Same).
// Cases TB-JL1..TB-JL9: the owner's cat track case both ways, the reach, held ends, kinds, the preview with no side effect, apply and
// undo, the button rule, pending pieces, both ends. TB-JL10: the box skip (TrailBox) gives the scan's answer bit for bit.
// TB-JL11..TB-JL14: a cat track's loose ends: listed and joined by Connect only, held by either station or a resort building, the stretch
// the join moves (TrailEndRules.Seam, Side).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void LooseJoinTests()
        {
            JlOwnerCase();
            JlReach();
            JlHeld();
            JlKinds();
            JlPreviewApplyUndo();
            JlButtonRule();
            JlPieces();
            JlBoxSkip();
            JlCatTracks();
            JlStretch();
        }

        private const byte JlG = TrailRules.TrailGroomed, JlC = TrailRules.TrailCatTrack, JlB = TrailRules.TrailBowl;
        private static readonly List<float2> JlNone = new List<float2>();

        private static bool JlOnSpine(float2 p, TrailShape host) => TrailRules.DistanceToSpine(host, p, out float _, out float _) <= TrailEditRules.HoldM;

        /// <summary>A cat track along x at z = 0, 12 m wide (the new trail of the owner's case).</summary>
        private static TrailShape JlTrack(float z = 0f) => TrailRules.Line(new float2(-400f, z), new float2(400f, z), 12f);

        private static float JlReachM => TrailEditRules.TouchReachM(12f, 40f);

        /// <summary>Past the bend (BendLengthM of the move) the joined shape keeps every point of the old one.</summary>
        private static bool JlKeptPastBend(TrailShape before, TrailShape after, bool atStart)
        {
            int k = atStart ? 0 : before.Count - 1, ka = atStart ? 0 : after.Count - 1;
            float bend = TrailEditRules.BendLengthM(math.distance(before.Pos[k], after.Pos[ka]), TrailRules.LengthM(before));
            float[] arc = TrailRules.Arc(before.Pos);
            float total = arc[before.Count - 1];
            var set = new HashSet<float2>(after.Pos);
            for (int i = 0; i < before.Count; i++)
            {
                float d = atStart ? arc[i] : total - arc[i];
                if (d > bend + 1f && !set.Contains(before.Pos[i]))
                    return false;
            }
            return true;
        }

        // TB-JL1, TB-JL2: the owner's case. A cat track built just below a trail's end: the end bends down onto it. A trail that starts just
        // below the track: its top bends up onto it. Each within the reach (both half widths + CorridorMarginM).
        private static void JlOwnerCase()
        {
            TrailShape track = JlTrack();
            float d = JlReachM - 0.5f;
            TrailShape above = TrailRules.Line(new float2(0f, 600f), new float2(0f, d), 40f);       // ends d above the track
            TrailShape below = TrailRules.Line(new float2(200f, -d), new float2(200f, -600f), 40f);  // starts d below it
            var shapes = new List<TrailShape> { above, below };
            List<LooseJoin> js = TrailJoinRules.JoinsOnto(shapes, new byte[] { JlG, JlG }, new[] { track }, JlC, JlNone, JlNone);
            LooseJoin? a = null, b = null;
            foreach (LooseJoin j in js)
            {
                if (j.Trail == 0) a = j;
                if (j.Trail == 1) b = j;
            }
            Check(js.Count == 2 && a.HasValue && b.HasValue, "TB-JL1", $"both trails join the new track ({js.Count} join(s))");
            if (!a.HasValue || !b.HasValue)
                return;
            TrailShape ja = a.Value.Shape, jb = b.Value.Shape;
            Check(!a.Value.AtStart && !a.Value.Both && JlOnSpine(ja.Pos[ja.Count - 1], track) && math.all(ja.Pos[0] == above.Pos[0]) &&
                  JlKeptPastBend(above, ja, false), "TB-JL1",
                  $"the end {d:F1} m above the track bends down onto its spine; the top and the trail past the bend stay");
            Check(b.Value.AtStart && !b.Value.Both && JlOnSpine(jb.Pos[0], track) && math.all(jb.Pos[jb.Count - 1] == below.Pos[below.Count - 1]) &&
                  JlKeptPastBend(below, jb, true), "TB-JL2",
                  $"the top {d:F1} m below the track bends up onto its spine; the bottom and the trail past the bend stay");
            var junctions = new List<TrailJunction>();
            TrailEditRules.FindJunctions(new List<TrailShape> { track, ja, jb }, junctions);
            bool merge = false, split = false;
            foreach (TrailJunction j in junctions)
            {
                merge |= j.Kind == JunctionKind.Merge && j.From == 1 && j.To == 0;
                split |= j.Kind == JunctionKind.Split && j.From == 2 && j.To == 0;
            }
            Check(merge && split, "TB-JL2", $"skiers pass: the joined end merges into the track, the joined top branches off it ({junctions.Count} junction(s))");
        }

        // TB-JL3: an end 1 m beyond the reach is not joined; an end past a track it crossed is never folded back (no wrong-way bend)
        private static void JlReach()
        {
            TrailShape track = JlTrack();
            TrailShape far = TrailRules.Line(new float2(0f, 600f), new float2(0f, JlReachM + 1f), 40f);
            TrailShape across = TrailRules.Line(new float2(100f, 300f), new float2(100f, -20f), 40f);   // crosses, ends 20 m past
            List<LooseJoin> js = TrailJoinRules.JoinsOnto(new List<TrailShape> { far, across }, new byte[] { JlG, JlG }, new[] { track }, JlC,
                                                         JlNone, JlNone);
            Check(js.Count == 0, "TB-JL3", $"an end {JlReachM + 1f:F1} m from the spine (reach {JlReachM:F1} m) and an end past the track stay ({js.Count} join(s))");
            TrailShape near = TrailRules.Line(new float2(0f, 600f), new float2(0f, JlReachM - 0.5f), 40f);
            Check(TrailJoinRules.JoinsOnto(new List<TrailShape> { near }, new byte[] { JlG }, new[] { track }, JlC, JlNone, JlNone).Count == 1,
                  "TB-JL3", "the same end 1.5 m nearer joins (the reach is the corridor touch rule)");
        }

        // TB-JL4: a held end never moves: on a lift station of its role (a bottom at a base station), or on another trail
        private static void JlHeld()
        {
            TrailShape track = JlTrack();
            float d = JlReachM - 0.5f;
            TrailShape atLift = TrailRules.Line(new float2(-100f, 600f), new float2(-100f, d), 40f);
            var bottoms = new List<float2> { new float2(-100f, d + 10f) };   // a base station 10 m from its end
            TrailShape trunk = TrailRules.Line(new float2(300f, 600f), new float2(300f, -600f), 40f);
            TrailShape branch = TrailRules.Line(new float2(150f, 500f), new float2(300f, 200f), 30f);   // ends on the trunk's spine
            var shapes = new List<TrailShape> { atLift, trunk, branch };
            List<LooseJoin> js = TrailJoinRules.JoinsOnto(shapes, new byte[] { JlG, JlG, JlG }, new[] { track }, JlC, JlNone, bottoms);
            bool liftMoved = false, branchMoved = false;
            foreach (LooseJoin j in js)
            {
                liftMoved |= j.Trail == 0;
                branchMoved |= j.Trail == 2;
            }
            Check(!liftMoved, "TB-JL4", "an end at a lift's base station stays (the skiers take the lift there)");
            Check(!branchMoved, "TB-JL4", "an end on another trail stays (it already joins that trail)");
            var at = new TrailEndTargets { LiftTops = JlNone, LiftBottoms = bottoms, Trails = shapes };
            Check(!TrailEndRules.Held(true, atLift.Pos[0], 40f, 0, JlG, at) && TrailEndRules.Held(false, atLift.Pos[atLift.Count - 1], 40f, 0, JlG, at), "TB-JL4",
                  "a base station holds an end, not a top (each end has its own role)");
        }

        // TB-JL5: a trail built beside them never moves a cat track's ends or a bowl's; a new bowl hosts nothing
        private static void JlKinds()
        {
            float d = JlReachM - 0.5f;
            TrailShape track = JlTrack();
            TrailShape oldTrack = TrailRules.Line(new float2(0f, 600f), new float2(0f, d), 12f);
            TrailShape bowl = TrailRules.Line(new float2(100f, 600f), new float2(100f, d), 60f);
            List<LooseJoin> js = TrailJoinRules.JoinsOnto(new List<TrailShape> { oldTrack, bowl }, new byte[] { JlC, JlB }, new[] { track }, JlC,
                                                         JlNone, JlNone);
            Check(js.Count == 0, "TB-JL5", "an old cat track and a bowl keep their ends (no build grades another track again)");
            TrailShape run = TrailRules.Line(new float2(0f, 600f), new float2(0f, d), 40f);
            Check(TrailJoinRules.JoinsOnto(new List<TrailShape> { run }, new byte[] { JlG }, new[] { track }, JlB, JlNone, JlNone).Count == 0,
                  "TB-JL5", "a new bowl takes no joined end (its mask has no spine)");
            Check(TrailJoinRules.JoinsOnto(new List<TrailShape> { run }, new byte[] { TrailRules.TrailNatural }, new[] { track }, JlC, JlNone, JlNone).Count == 1,
                  "TB-JL5", "a natural trail's end joins like a groomed one");
        }

        // TB-JL6, TB-JL7: the preview has no side effect (Cancel leaves the trails as they were); applying the previewed shape is the build's
        // join and leaves nothing to join; undo restores the saved shape exactly; a trail changed since the preview is not joined (Same)
        private static void JlPreviewApplyUndo()
        {
            TrailShape track = JlTrack();
            TrailShape above = TrailRules.Line(new float2(0f, 600f), new float2(0f, JlReachM - 0.5f), 40f);
            TrailShape saved = TrailEditRules.Copy(above);
            var shapes = new List<TrailShape> { above };
            List<LooseJoin> preview = TrailJoinRules.JoinsOnto(shapes, new byte[] { JlG }, new[] { track }, JlC, JlNone, JlNone);
            Check(preview.Count == 1 && TrailJoinRules.Same(above, saved) && ReferenceEquals(shapes[0], above), "TB-JL6",
                  "the preview computes the join and writes nothing (Cancel and Ctrl+Z on the pending trail leave the trail as it was)");
            if (preview.Count != 1)
                return;
            shapes[0] = preview[0].Shape;   // the build: the create's undo step holds the snapshot of 'saved'
            List<LooseJoin> again = TrailJoinRules.JoinsOnto(shapes, new byte[] { JlG }, new[] { track }, JlC, JlNone, JlNone);
            Check(again.Count == 0, "TB-JL7", "after the join the end is held: nothing left to join");
            shapes[0] = saved;   // the undo restores the snapshot
            Check(TrailJoinRules.Same(shapes[0], above) && !TrailJoinRules.Same(preview[0].Shape, above), "TB-JL7",
                  "undo gives back the shape before the join, point for point");
            TrailShape moved = TrailEditRules.MoveNode(above, TrailEditRules.Controls(above)[0], new float2(30f, 600f), out int _);
            Check(moved != null && !TrailJoinRules.Same(moved, above), "TB-JL7", "a handle edit after the preview makes the trail differ: its join is skipped");
        }

        // TB-JL8: the button rule. The row's Connect shows for a loose end another trail could take; it hides when the end is held,
        // after the join, and for a trail of the same group (one old run's network). Both ends join in one step (chained).
        private static void JlButtonRule()
        {
            float d = JlReachM - 0.5f;
            TrailShape track = JlTrack();
            TrailShape above = TrailRules.Line(new float2(0f, 600f), new float2(0f, d), 40f);
            TrailShape lone = TrailRules.Line(new float2(-300f, 600f), new float2(-300f, JlReachM + 1f), 40f);   // 1 m beyond reach
            var shapes = new List<TrailShape> { track, above, lone };
            var kinds = new byte[] { JlC, JlG, JlG };
            List<LooseJoin> ends = TrailJoinRules.LooseEnds(shapes, kinds, new long[] { 0, 1, 2 }, JlNone, JlNone);
            bool shown = ends.Count == 1 && ends[0].Trail == 1 && !ends[0].AtStart && ends[0].Host == 0;
            Check(shown, "TB-JL8", $"shown: the trail whose bottom stops short of the track ({ends.Count} loose end(s)); hidden: the track and the far trail");
            Check(TrailJoinRules.LooseEnds(shapes, kinds, new long[] { 0, 0, 2 }, JlNone, JlNone).Count == 0, "TB-JL8",
                  "hidden: a trail of the same old run is never the host");
            if (shown)
            {
                shapes[1] = ends[0].Shape;
                Check(TrailJoinRules.LooseEnds(shapes, kinds, new long[] { 0, 1, 2 }, JlNone, JlNone).Count == 0, "TB-JL8", "hidden after the join");
            }
            // both ends: a trail between two tracks joins both in one step
            TrailShape low = JlTrack(-700f);
            TrailShape between = TrailRules.Line(new float2(250f, -d), new float2(250f, -700f + d), 40f);
            var two = new List<TrailShape> { track, low, between };
            var found = new List<LooseJoin>();
            int n = TrailJoinRules.LooseEndsOf(2, two, new byte[] { JlC, JlC, JlG }, new long[] { 0, 1, 2 }, JlNone, JlNone,
                                               new List<TrailShape>(), new List<int>(), found, true);
            TrailShape last = n == 2 ? found[1].Shape : null;
            Check(n == 2 && JlOnSpine(last.Pos[0], track) && JlOnSpine(last.Pos[last.Count - 1], low), "TB-JL8",
                  $"a trail short of a track at each end joins both in one step ({n} end(s))");
            List<LooseJoin> build = TrailJoinRules.JoinsOnto(new List<TrailShape> { between }, new byte[] { JlG }, new[] { track, low }, JlC, JlNone, JlNone);
            Check(build.Count == 1 && build[0].Both && JlOnSpine(build[0].Shape.Pos[0], track) &&
                  JlOnSpine(build[0].Shape.Pos[build[0].Shape.Count - 1], low), "TB-JL8",
                  "at build the two joins of one trail are one entry with both bends (one write, one undo)");
        }

        // TB-JL9: the pending pieces: each existing end joins the piece its corridor touches (Host = the piece index, the piece's create applies it)
        private static void JlPieces()
        {
            float d = JlReachM - 0.5f;
            TrailShape p0 = TrailRules.Line(new float2(-400f, 0f), new float2(0f, 0f), 12f);
            TrailShape p1 = TrailRules.Line(new float2(0f, 0f), new float2(400f, -100f), 12f);
            TrailShape a = TrailRules.Line(new float2(-200f, 600f), new float2(-200f, d), 40f);
            TrailShape b = TrailRules.Line(new float2(300f, 600f), new float2(300f, -75f + d), 40f);
            List<LooseJoin> js = TrailJoinRules.JoinsOnto(new List<TrailShape> { a, b }, new byte[] { JlG, JlG }, new[] { p0, p1 }, JlC, JlNone, JlNone);
            int onP0 = -1, onP1 = -1;
            foreach (LooseJoin j in js)
            {
                if (j.Trail == 0) onP0 = j.Host;
                if (j.Trail == 1) onP1 = j.Host;
            }
            Check(js.Count == 2 && onP0 == 0 && onP1 == 1, "TB-JL9", $"each end joins the piece beside it (hosts {onP0}, {onP1})");
        }

        // TB-JL10: LooseEnds and JoinsOnto with the box skip equal the full scan bit for bit (every field, every joined point) on seeded
        // random layouts: bent trails of mixed widths, kinds and groups, ends near other trails, lift stations, pending pieces.
        private static void JlBoxSkip()
        {
            var rng = new System.Random(224);
            int layouts = 0, joins = 0, ends = 0, bad = 0;
            var fastTime = new System.Diagnostics.Stopwatch();
            var fullTime = new System.Diagnostics.Stopwatch();
            for (int layout = 0; layout < 40; layout++)
            {
                var shapes = new List<TrailShape>();
                var kinds = new List<byte>();
                var groups = new List<long>();
                int n = 6 + rng.Next(20);
                for (int t = 0; t < n; t++)
                {
                    shapes.Add(JlBent(rng, t > 0 && rng.NextDouble() < 0.5 ? shapes[rng.Next(t)] : null));
                    double k = rng.NextDouble();
                    kinds.Add(k < 0.6 ? JlG : k < 0.75 ? TrailRules.TrailNatural : k < 0.92 ? JlC : JlB);
                    groups.Add(rng.NextDouble() < 0.2 && t > 0 ? groups[rng.Next(t)] : t);
                }
                var tops = new List<float2>();
                var bottoms = new List<float2>();
                for (int l = 0; l < 3; l++)
                {
                    TrailShape s = shapes[rng.Next(n)];
                    tops.Add(s.Pos[0] + new float2((float)rng.NextDouble() * 40f - 20f, (float)rng.NextDouble() * 40f - 20f));
                    bottoms.Add(s.Pos[s.Count - 1] + new float2((float)rng.NextDouble() * 40f - 20f, (float)rng.NextDouble() * 40f - 20f));
                }
                fastTime.Start();
                var lots = new List<float2[]> { JlLot(shapes[rng.Next(n)].Pos[0] + 30f) };
                List<LooseJoin> fast = TrailJoinRules.LooseEnds(shapes, kinds, groups, tops, bottoms, buildings: lots);
                fastTime.Stop();
                fullTime.Start();
                List<LooseJoin> full = TrailJoinRules.LooseEnds(shapes, kinds, groups, tops, bottoms, prune: false, buildings: lots);
                fullTime.Stop();
                if (!JlSameJoins(fast, full))
                    bad++;
                var added = new List<TrailShape> { JlBent(rng, shapes[rng.Next(n)]), JlBent(rng, null) };
                List<LooseJoin> fastAdd = TrailJoinRules.JoinsOnto(shapes, kinds, added, JlC, tops, bottoms);
                List<LooseJoin> fullAdd = TrailJoinRules.JoinsOnto(shapes, kinds, added, JlC, tops, bottoms, prune: false);
                if (!JlSameJoins(fastAdd, fullAdd))
                    bad++;
                layouts++;
                ends += 2 * n;
                joins += full.Count + fullAdd.Count;
            }
            Console.WriteLine($"INFO  TB-JL10 LooseEnds over {layouts} layouts: {fastTime.Elapsed.TotalMilliseconds:F1} ms with the box skip, " +
                              $"{fullTime.Elapsed.TotalMilliseconds:F1} ms scanning every trail; {joins} join(s)");
            Check(bad == 0 && joins >= 40, "TB-JL10",
                  $"the box skip equals the full scan on {layouts} random layouts ({ends} trail ends, {joins} joins found): {bad} differ");
        }

        /// <summary>A 40 x 40 m lot.</summary>
        private static float2[] JlLot(float2 c) =>
            new[] { c + new float2(-20f, -20f), c + new float2(20f, -20f), c + new float2(20f, 20f), c + new float2(-20f, 20f) };

        // TB-JL11: a cat track's loose end is listed; unknown buildings list none. TB-JL12: either station holds either end.
        // TB-JL13: a resort building within the supply distance of the track holds its end, one farther off does not.
        private static void JlCatTracks()
        {
            float reach = TrailEditRules.TouchReachM(40f, 12f), d = reach - 1f;
            TrailShape trail = TrailRules.Line(new float2(-400f, 0f), new float2(400f, 0f), 40f);
            TrailShape track = TrailRules.Line(new float2(0f, 600f), new float2(0f, d), 12f);
            var shapes = new List<TrailShape> { trail, track };
            var kinds = new byte[] { JlG, JlC };
            var groups = new long[] { 0, 1 };
            var noLots = new List<float2[]>();
            List<LooseJoin> Ends(List<float2> tops, List<float2> bottoms, List<float2[]> lots) =>
                TrailJoinRules.LooseEnds(shapes, kinds, groups, tops, bottoms, buildings: lots);
            List<LooseJoin> ends = Ends(JlNone, JlNone, noLots);
            Check(ends.Count == 1 && ends[0].Trail == 1 && !ends[0].AtStart && ends[0].Host == 0 && JlOnSpine(ends[0].Shape.Pos[ends[0].Shape.Count - 1], trail) &&
                  JlKeptPastBend(track, ends[0].Shape, false), "TB-JL11", $"a cat track that ends {d:F0} m short of a trail has one loose end ({ends.Count})");
            Check(Ends(JlNone, JlNone, null).Count == 0, "TB-JL11", "before the resort buildings are known no cat track end is called loose");
            if (ends.Count == 1)
            {
                shapes[1] = ends[0].Shape;
                Check(Ends(JlNone, JlNone, noLots).Count == 0, "TB-JL11", "after Connect nothing is left to join");
                shapes[1] = track;
            }
            var near = new List<float2> { new float2(15f, d) };
            Check(Ends(near, JlNone, noLots).Count == 0 && Ends(JlNone, near, noLots).Count == 0, "TB-JL12", "a top or a base station at a cat track's end holds it");
            float beside = TrailEndRules.StationReachM + 6f + TrailEndRules.BuildingLinkM;
            Check(Ends(new List<float2> { new float2(beside - 0.5f, d) }, JlNone, noLots).Count == 0, "TB-JL12", $"a cat track that ends {beside - 0.5f:F0} m from a station is beside it");
            Check(Ends(new List<float2> { new float2(beside + 0.5f, d) }, JlNone, noLots).Count == 1, "TB-JL12", "a station farther off holds nothing");
            kinds[1] = JlG;
            Check(Ends(near, JlNone, noLots).Count == 1 && Ends(JlNone, near, noLots).Count == 0, "TB-JL12", "a trail's bottom is held by a base station only");
            Check(Ends(JlNone, JlNone, new List<float2[]> { JlLot(new float2(30f, d)) }).Count == 1, "TB-JL13", "a building holds no trail end");
            kinds[1] = JlC;
            float hold = 6f + TrailEndRules.BuildingLinkM;
            Check(Ends(JlNone, JlNone, new List<float2[]> { JlLot(new float2(20f + hold - 0.5f, d)) }).Count == 0, "TB-JL13", "a cat track that ends at a lodge keeps its end");
            Check(Ends(JlNone, JlNone, new List<float2[]> { JlLot(new float2(20f + hold + 0.5f, d)) }).Count == 1, "TB-JL13", "a lodge out of supply distance holds nothing");
            Check(Ends(JlNone, JlNone, new List<float2[]> { JlLot(new float2(0f, d)) }).Count == 0, "TB-JL13", "an end on the lot is held");
            Check(TrailEndRules.BuildingLinkM == LiftServedRule.LinkMeters, "TB-JL13", "the building distance is the lodge supply's");
        }

        // TB-JL14: the stretch a join moves: from the seam to the end; every point on the kept side is the old one, bit for bit
        private static void JlStretch()
        {
            var rng = new System.Random(266);
            int bad = 0, n = 0;
            for (int i = 0; i < 200; i++)
            {
                TrailShape s = JlBent(rng, null);
                bool atStart = rng.Next(2) == 0;
                int k = atStart ? 0 : s.Count - 1;
                float2 to = s.Pos[k] + new float2((float)rng.NextDouble() * 80f - 40f, (float)rng.NextDouble() * 80f - 40f);
                TrailShape j = TrailEditRules.BendEnd(s, atStart, to);
                int seam = TrailEndRules.Seam(s, j, atStart);
                if (seam < 0)
                {
                    bad++;
                    continue;
                }
                List<float2> moved = TrailEndRules.Side(j, seam, atStart, true), kept = TrailEndRules.Side(j, seam, atStart, false);
                bool ok = moved.Count + kept.Count == j.Count + 1 && moved.Count >= 2;
                ok &= atStart ? moved[0].Equals(to) && moved[moved.Count - 1].Equals(kept[0]) : moved[moved.Count - 1].Equals(to) && moved[0].Equals(kept[kept.Count - 1]);
                for (int q = 0; ok && q < kept.Count; q++)
                    ok &= kept[q].Equals(s.Pos[atStart ? s.Count - kept.Count + q : q]);
                float length = 0f;
                for (int q = 1; q < moved.Count; q++)
                    length += math.distance(moved[q - 1], moved[q]);
                ok &= length <= TrailEditRules.BendLengthM(math.distance(s.Pos[k], to), TrailRules.LengthM(s)) + math.distance(s.Pos[k], to) + 2f * TrailRules.PointStepM;
                n++;
                bad += ok ? 0 : 1;
            }
            Check(bad == 0, "TB-JL14", $"the moved stretch and the kept side split the joined trail at the seam on {n} random joins: {bad} wrong");
        }

        /// <summary>A bent trail of 3-5 straight legs, 12-60 m wide, inside a 3 km square; near <paramref name="near"/> (its end within about
        /// the touch reach of a point of it) when given.</summary>
        private static TrailShape JlBent(System.Random rng, TrailShape near)
        {
            float2 start;
            if (near != null)
            {
                float2 on = near.Pos[rng.Next(near.Count)];
                float a = (float)(rng.NextDouble() * 2.0 * Math.PI), r = 20f + (float)rng.NextDouble() * 60f;
                start = on + r * new float2(math.cos(a), math.sin(a));
            }
            else
                start = new float2((float)rng.NextDouble() * 3000f, (float)rng.NextDouble() * 3000f);
            float width = 12f + (float)rng.NextDouble() * 48f;
            float heading = (float)(rng.NextDouble() * 2.0 * Math.PI);
            var pos = new List<float2>();
            var wid = new List<float>();
            float2 p = start;
            int legs = 3 + rng.Next(3);
            for (int leg = 0; leg < legs; leg++)
            {
                heading += (float)(rng.NextDouble() - 0.5);
                float2 q = p + (80f + (float)rng.NextDouble() * 200f) * new float2(math.cos(heading), math.sin(heading));
                TrailShape line = TrailRules.Line(p, q, width);
                for (int k = leg == 0 ? 0 : 1; k < line.Count; k++)
                {
                    pos.Add(line.Pos[k]);
                    wid.Add(width * (0.8f + 0.4f * (float)rng.NextDouble()));
                }
                p = q;
            }
            var s = new TrailShape(pos.Count);
            for (int k = 0; k < pos.Count; k++)
            {
                s.Pos[k] = pos[k];
                s.Width[k] = wid[k];
                s.Flags[k] = k == 0 || k == pos.Count - 1 ? TrailRules.PointControl : 0;
            }
            return s;
        }

        /// <summary>Two join lists alike in every field: trail, ends, host, the snap (kind, point, target, arc, distance, width) and every point,
        /// width and flag of the joined shape (exact float equality).</summary>
        private static bool JlSameJoins(List<LooseJoin> a, List<LooseJoin> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                LooseJoin x = a[i], y = b[i];
                if (x.Trail != y.Trail || x.AtStart != y.AtStart || x.Both != y.Both || x.Host != y.Host)
                    return false;
                SnapPoint u = x.Snap, v = y.Snap;
                if (u.Kind != v.Kind || !u.Pos.Equals(v.Pos) || u.Target != v.Target || !u.AtM.Equals(v.AtM) || !u.DistanceM.Equals(v.DistanceM) ||
                    !u.HostWidthM.Equals(v.HostWidthM))
                    return false;
                if ((x.Shape == null) != (y.Shape == null))
                    return false;
                if (x.Shape != null)
                {
                    if (x.Shape.Count != y.Shape.Count)
                        return false;
                    for (int k = 0; k < x.Shape.Count; k++)
                        if (!x.Shape.Pos[k].Equals(y.Shape.Pos[k]) || !x.Shape.Width[k].Equals(y.Shape.Width[k]) || x.Shape.Flags[k] != y.Shape.Flags[k])
                            return false;
                }
            }
            return true;
        }
    }
}
