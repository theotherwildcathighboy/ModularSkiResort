// The trail tool's pending trail, TrailPendingRules.cs. Cases TB-PD1..TB-PD8:
// - TB-PD1 a stroke becomes the pending trail; a click (no shape) keeps it; a second stroke apart from it is one more piece, one undo takes it back
// - TB-PD2 edits: a node move is one step, undo restores the exact shape; every step is kept (a dropped one would make the last step back discard several strokes)
// - TB-PD3 Ctrl+Z past the first step: Undo is false with no step left (the tool then discards the stroke)
// - TB-PD4 split and cut through Apply: two pieces, undo back to one; a cut of the whole piece leaves nothing, undo restores it
// - TB-PD5 join of two pending pieces (end meets start): one piece, undo back to two; bad indexes refused, nothing changes
// - TB-PD6 Blocker: too short, unknown kind, money (the total of every piece), may go; nothing pending blocks
// - TB-PD7 Clear drops pieces and history; the revision moves on every change and not on a refused one
// - TB-PD8 Create would bill exactly the fee TrailSystem.Create charges per piece (the pieces' fees add up to the Blocker's total)

using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void PendingTests()
        {
            PendingStrokeAndAdd();
            PendingEditsAndDepth();
            PendingSections();
            PendingJoin();
            PendingBlocker();
            PendingClear();
        }

        private static bool SameShape(TrailShape a, TrailShape b)
        {
            if (a == null || b == null || a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
                if (math.any(a.Pos[i] != b.Pos[i]) || a.Width[i] != b.Width[i] || a.Flags[i] != b.Flags[i])
                    return false;
            return true;
        }

        // TB-PD1, TB-PD3
        private static void PendingStrokeAndAdd()
        {
            var p = new TrailPending();
            Check(p.Count == 0 && p.UndoDepth == 0, "TB-PD1a", "a new pending model holds nothing");
            Check(!p.AddStroke(null) && p.Count == 0, "TB-PD1b", "a click (no shape) starts nothing");
            TrailShape a = Straight(200f);
            Check(p.AddStroke(a) && p.Count == 1 && ReferenceEquals(p[0], a) && p.UndoDepth == 0, "TB-PD1c",
                $"a stroke becomes the pending trail with no step to undo (count {p.Count}, depth {p.UndoDepth})");
            Check(!p.AddStroke(null) && p.Count == 1 && ReferenceEquals(p[0], a), "TB-PD1d", "a click with a trail pending keeps it");
            var dot = new TrailShape(1);
            Check(!p.AddStroke(dot) && ReferenceEquals(p[0], a), "TB-PD1e", "a one-point shape keeps the pending trail");
            TrailShape b = TrailRules.Line(new float2(100f, 0f), new float2(100f, 300f), 40f);
            Check(p.AddStroke(b) && p.Count == 2 && ReferenceEquals(p[0], a) && ReferenceEquals(p[1], b) && p.UndoDepth == 1, "TB-PD1f",
                $"a second stroke apart from the first is one more piece, the first stays, one step back (count {p.Count}, depth {p.UndoDepth})");
            Check(p.Undo() && p.Count == 1 && ReferenceEquals(p[0], a) && p.UndoDepth == 0, "TB-PD1g", "one undo takes the second stroke back");
            Check(!p.Undo() && p.Count == 1, "TB-PD3", "no step left: Undo is false and the pending trail stays (the tool discards it)");
        }

        // TB-PD2
        private static void PendingEditsAndDepth()
        {
            var p = new TrailPending();
            TrailShape s = Straight(300f);
            p.AddStroke(s);
            int k = InnerControl(s);
            TrailShape moved = TrailEditRules.MoveNode(s, k, s.Pos[k] + new float2(25f, 0f), out int _);
            Check(moved != null && p.Apply(0, moved) && p.UndoDepth == 1 && ReferenceEquals(p[0], moved), "TB-PD2a", "a node move is one step");
            Check(p.Undo() && SameShape(p[0], s), "TB-PD2b", "undo restores the exact shape");
            Check(!p.Apply(1, moved) && !p.Apply(-1, moved) && p.UndoDepth == 0, "TB-PD2c", "a bad piece index changes nothing");
            for (int i = 0; i < TrailRules.UndoDepth + 5; i++)
            {
                TrailShape w = TrailEditRules.EdgeDrag(p[0], k, true, 1f, false, out int _, out float _);
                p.Apply(0, w ?? p[0]);
            }
            Check(p.UndoDepth == TrailRules.UndoDepth + 5, "TB-PD2d", $"the history keeps all {TrailRules.UndoDepth + 5} steps, has {p.UndoDepth}");
            int undone = 0;
            while (p.Undo())
                undone++;
            Check(undone == TrailRules.UndoDepth + 5 && p.Count == 1, "TB-PD2e", $"{undone} undos, then none; the trail is still pending");
        }

        // TB-PD4
        private static void PendingSections()
        {
            var p = new TrailPending();
            TrailShape s = Straight(300f);
            p.AddStroke(s);
            int k = InnerControl(s);
            Check(TrailEditRules.Split(s, k, out TrailShape head, out TrailShape tail), "TB-PD4a", "the test trail splits at its inner control node");
            Check(p.Apply(0, head, tail) && p.Count == 2 && ReferenceEquals(p[0], head) && ReferenceEquals(p[1], tail), "TB-PD4b",
                $"a split makes two pieces in order (count {p.Count})");
            Check(p.Undo() && p.Count == 1 && SameShape(p[0], s), "TB-PD4c", "undo joins them back into the stroke");
            Check(p.Apply(0, null, null) && p.Count == 0 && p.UndoDepth == 1, "TB-PD4d", "a cut of the whole piece leaves nothing pending, one step");
            Check(p.Undo() && p.Count == 1 && SameShape(p[0], s), "TB-PD4e", "undo restores the cut piece");
            Check(p.Apply(0) && p.Count == 0, "TB-PD4f", "a removed piece goes");
            TrailShape fresh = Straight(120f);
            var q = new TrailPending();
            q.AddStroke(s);
            q.Apply(0);
            Check(q.AddStroke(fresh) && q.UndoDepth == 0 && !q.Undo() && ReferenceEquals(q[0], fresh), "TB-PD4h",
                "a stroke after every piece was cut away starts fresh: its first Ctrl+Z discards it, never an older state");
            int[] c = TrailEditRules.Controls(s);
            TrailEditRules.Cut(s, c[0], c[1], out TrailShape h2, out TrailShape t2);
            p.Undo();
            Check(p.Apply(0, h2, t2) && p.Count == (h2 != null ? 1 : 0) + (t2 != null ? 1 : 0), "TB-PD4g",
                $"a cut keeps the pieces long enough to be trails (count {p.Count})");
        }

        // TB-PD5
        private static void PendingJoin()
        {
            var p = new TrailPending();
            TrailShape s = Straight(300f);
            p.AddStroke(s);
            int k = InnerControl(s);
            TrailEditRules.Split(s, k, out TrailShape head, out TrailShape tail);
            p.Apply(0, head, tail);
            TrailShape joined = TrailEditRules.Join(p[0], p[1]);
            Check(joined != null && p.Join(0, 1, joined) && p.Count == 1 && ReferenceEquals(p[0], joined), "TB-PD5a", "two pieces join into one");
            Check(p.Undo() && p.Count == 2, "TB-PD5b", "undo splits them again");
            int depth = p.UndoDepth;
            Check(!p.Join(0, 0, joined) && !p.Join(0, 5, joined) && !p.Join(0, 1, null) && p.Count == 2 && p.UndoDepth == depth, "TB-PD5c",
                "a join of a piece with itself, a bad index or no shape changes nothing");
        }

        // TB-PD6, TB-PD8
        private static void PendingBlocker()
        {
            byte kind = TrailRules.TrailGroomed;
            TrailShape s = Straight(300f);
            int fee1 = TrailRules.Fee(kind, 0, TrailRules.AreaM2(s));
            var one = new[] { s };
            Check(TrailPending.Blocker(one, kind, 0, long.MaxValue, out int fee) == null && fee == fee1 && fee1 > 0, "TB-PD6a",
                $"a sound trail may be created (fee {fee}, expected {fee1})");
            Check(TrailPending.Blocker(new[] { Straight(10f) }, kind, 0, long.MaxValue, out int f0) == "REFUSE_SHORT" && f0 == 0, "TB-PD6b",
                "a trail under the minimum length blocks Create (REFUSE_SHORT)");
            Check(TrailPending.Blocker(one, 200, 0, long.MaxValue, out int _) == "REFUSE_SHAPE", "TB-PD6c", "an unknown kind blocks Create");
            Check(TrailPending.Blocker(one, kind, 0, fee1 - 1, out int f1) == "REFUSE_MONEY" && f1 == fee1, "TB-PD6d",
                "a city that cannot pay blocks Create; the fee is still named");
            Check(TrailPending.Blocker(one, kind, 0, fee1, out int _) == null, "TB-PD6e", "exactly the fee in the bank may go");
            TrailShape b = TrailRules.Line(new float2(200f, 0f), new float2(200f, 150f), 30f);
            int fee2 = TrailRules.Fee(kind, 0, TrailRules.AreaM2(b));
            var two = new[] { s, b };
            Check(TrailPending.Blocker(two, kind, 0, long.MaxValue, out int total) == null && total == fee1 + fee2, "TB-PD8",
                $"two pieces bill the sum of their own fees ({total} = {fee1} + {fee2}), as TrailSystem.Create charges each");
            Check(TrailPending.Blocker(two, kind, 0, fee1 + fee2 - 1, out int _) == "REFUSE_MONEY", "TB-PD6f",
                "money is judged on the total, never piece by piece (no half-built Create)");
            Check(TrailPending.Blocker(new TrailShape[0], kind, 0, long.MaxValue, out int _) != null, "TB-PD6g", "nothing pending blocks Create");

            // each refused piece has its bit, so the tool marks those and not the others
            string Why(TrailShape[] of, long money, out ulong refused) => TrailPending.Blocker(of, kind, 0, money, null, null, null, out int _, out refused);
            TrailShape tiny = Straight(10f);
            Check(Why(new[] { s, tiny, b, tiny }, long.MaxValue, out ulong r1) == "REFUSE_SHORT" && r1 == 0b1010UL, "TB-PD9",
                $"the second and the fourth trail are too short, the others stay clean ({r1:x})");
            Check(Why(two, fee1, out ulong r2) == "REFUSE_MONEY" && r2 == 0UL, "TB-PD9b", "the money is about all of them, no piece is marked");
            Check(Why(two, long.MaxValue, out ulong r3) == null && r3 == 0UL, "TB-PD9c", "nothing is marked while Create may go");
            var many = new TrailShape[70];
            for (int i = 0; i < many.Length; i++)
                many[i] = i == 69 ? tiny : s;
            Check(Why(many, long.MaxValue, out ulong r4) == "REFUSE_SHORT" && r4 == 0UL, "TB-PD9d", "past 64 trails the refusal still stands, without a mark");
        }

        // TB-PD7
        private static void PendingClear()
        {
            var p = new TrailPending();
            int r0 = p.Revision;
            p.AddStroke(null);
            Check(p.Revision == r0, "TB-PD7a", "a refused stroke does not move the revision");
            p.AddStroke(Straight(200f));
            p.AddStroke(Straight(250f));
            Check(p.Revision == r0 + 2, "TB-PD7b", $"each stroke moves the revision ({p.Revision - r0})");
            p.Clear();
            Check(p.Count == 0 && p.UndoDepth == 0 && !p.Undo(), "TB-PD7c", "Clear drops the pieces and the history (Create, Cancel, a close)");
        }
    }
}
