// Loose trail ends join a new trail at build time and through the hub's Join loose end (TrailJoinRules: JoinsOnto, LooseEnds, Same).
// Cases TB-JL1..TB-JL9: the owner's cat track case both ways, the reach, held ends, kinds, the preview with no side effect, apply and
// undo, the button rule, pending pieces, both ends.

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
            Check(TrailJoinRules.Held(atLift.Pos[0], true, JlNone, bottoms, shapes, 0) == false &&
                  TrailJoinRules.Held(atLift.Pos[atLift.Count - 1], false, JlNone, bottoms, shapes, 0), "TB-JL4",
                  "a base station holds an end, not a top (each end has its own role)");
        }

        // TB-JL5: a cat track's ends never move, a bowl's neither; a new bowl hosts nothing
        private static void JlKinds()
        {
            float d = JlReachM - 0.5f;
            TrailShape track = JlTrack();
            TrailShape oldTrack = TrailRules.Line(new float2(0f, 600f), new float2(0f, d), 12f);
            TrailShape bowl = TrailRules.Line(new float2(100f, 600f), new float2(100f, d), 60f);
            List<LooseJoin> js = TrailJoinRules.JoinsOnto(new List<TrailShape> { oldTrack, bowl }, new byte[] { JlC, JlB }, new[] { track }, JlC,
                                                         JlNone, JlNone);
            Check(js.Count == 0, "TB-JL5", "an old cat track and a bowl keep their ends (a cat track stays on the ground it was graded on)");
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

        // TB-JL8: the button rule. The row's Join loose end shows for a loose end another trail could take; it hides when the end is held,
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
    }
}
