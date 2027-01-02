// What an undo of the trail tool gives back, and what it must not (TrailRules, TrailPressRules, TrailSnowRules.Fit). Cases TB-UN1..TB-UN6:
// - TB-UN1 a trail that went without a step of its own (the planner's Undo, a bulldozed sign) is never paid back by Ctrl+Z
// - TB-UN2 which steps are void, and what a step pays back when only some of its trails stand
// - TB-UN3 the snow of a step lies as it did for 6 game hours, then the snow of today stays; TB-UN4 the parts of today's snow by place
// - TB-UN5 a still press is a click however long it lasts, and two snaps alone draw no trail
// - TB-UN6 the sources: the glade trees of a cut and a delete, the focus, a released track at a close, a right click and the hub's changes,
//   and the planner's Undo: its trees after its trails

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>One undo step as TrailSystem holds it: the trails it made, changed and deleted by number, and its money.</summary>
        private sealed class UnStep
        {
            public int[] Created = new int[0], Changed = new int[0], Deleted = new int[0], Costs = new int[0];
            public int Charged, CreatedFee;
            public bool Joins;
        }

        /// <summary>Ctrl+Z on <paramref name="stack"/> (last = newest) until it is empty: the money the city gets back.</summary>
        private static int UnUndoAll(List<UnStep> stack, HashSet<int> live)
        {
            int city = 0;
            for (int k = stack.Count - 1; k >= 0; k--)
            {
                UnStep s = stack[k];
                int made = s.Created.Count(live.Contains), kept = s.Changed.Count(live.Contains);
                if (TrailRules.UndoIsVoid(s.Joins, s.Created.Length, made, s.Changed.Length, kept))
                    continue;
                city += TrailRules.UndoMoney(TrailRules.LiveCharged(s.Charged, s.CreatedFee, made > 0, s.Costs, i => live.Contains(s.Changed[i])));
                foreach (int t in s.Created)
                    live.Remove(t);
                foreach (int t in s.Deleted)
                    live.Add(t);
            }
            return city;
        }

        private static void UndoStepTests()
        {
            const string P = "TB-UN1";
            // trail 1 is the planner's (paid 5000), trail 2 the player's (9000). The join makes them one, with all they paid.
            UnStep Draw(int trail, int fee) => new UnStep { Created = new[] { trail }, Charged = TrailRules.ChargedForCost(fee), CreatedFee = TrailRules.ChargedForCost(fee) };
            var join = new UnStep { Changed = new[] { 1 }, Deleted = new[] { 2 } };
            int city = -5000 - 9000 + UnUndoAll(new List<UnStep> { Draw(2, 9000), join }, new HashSet<int> { 1 });
            Check(city == -5000, P, "both undone: only the planner's trail stays paid: " + city);
            city = -5000 - 9000 + TrailRules.Refund(14000) + UnUndoAll(new List<UnStep> { Draw(2, 9000), join }, new HashSet<int>());
            Check(city == 0, P, $"the planner's Undo refunded the joined trail: Ctrl+Z pays nothing more (the city ends at {city}, not 0)");
            city = -9000 + UnUndoAll(new List<UnStep> { Draw(2, 9000) }, new HashSet<int>());
            Check(city == -9000, P, $"a bulldozed sign takes its trails without a refund: Ctrl+Z pays none (the city ends at {city}, not -9000)");
            city = -9000 - 700 + UnUndoAll(new List<UnStep> { Draw(2, 9000), new UnStep { Changed = new[] { 2 }, Charged = 700 } }, new HashSet<int>());
            Check(city == -9700, P, "nor after an edit of that trail");
            // trail 3 pulled the ends of 1 and 2 to itself, and trail 1 lost a park feature with it (300 back)
            var pull = new UnStep { Created = new[] { 3 }, Changed = new[] { 1, 2 }, Joins = true, CreatedFee = 4000, Costs = new[] { -300, 0 }, Charged = 3700 };
            Check(UnUndoAll(new List<UnStep> { pull }, new HashSet<int> { 1, 2, 3 }) == 3700, P, "a create with its joins: all of it comes back");
            Check(UnUndoAll(new List<UnStep> { pull }, new HashSet<int> { 1, 2 }) == -300, P, "the new trail is gone: its fee stays out, the feature is paid for again");
            Check(UnUndoAll(new List<UnStep> { pull }, new HashSet<int> { 2, 3 }) == 4000, P, "the bent trail is gone: nothing is charged for its feature");
            Check(UnUndoAll(new List<UnStep> { pull }, new HashSet<int>()) == 0, P, "all gone: nothing");

            const string V = "TB-UN2";
            Check(!TrailRules.UndoIsVoid(false, 0, 0, 0, 0), V, "the undo of a delete always works");
            Check(TrailRules.UndoIsVoid(false, 1, 0, 0, 0) && !TrailRules.UndoIsVoid(false, 1, 1, 0, 0), V, "a create stands as long as its trail");
            Check(TrailRules.UndoIsVoid(false, 0, 0, 1, 0) && !TrailRules.UndoIsVoid(false, 0, 0, 3, 1), V, "a change stands as long as one of its trails");
            Check(TrailRules.UndoIsVoid(false, 1, 0, 1, 1) && TrailRules.UndoIsVoid(false, 1, 1, 1, 0) && !TrailRules.UndoIsVoid(false, 1, 1, 1, 1), V,
                  "a split or a cut needs the trail and its piece");
            Check(TrailRules.UndoIsVoid(true, 1, 0, 2, 0) && !TrailRules.UndoIsVoid(true, 1, 0, 2, 1) && !TrailRules.UndoIsVoid(true, 1, 1, 2, 0), V, "a create with joins: any of them");

            const string S = "TB-UN3";
            const uint hour = 262144u / 24u;
            Check(TrailRules.SnowComesBack(1000u, 1000u) && TrailRules.SnowComesBack(1000u + 6u * hour, 1000u) && !TrailRules.SnowComesBack(1001u + 6u * hour, 1000u) &&
                  !TrailRules.SnowComesBack(1000u + 30u * 24u * hour, 1000u) && TrailRules.SnowComesBack(hour, uint.MaxValue - hour), S, "6 game hours, also over the end of the frame counter");

            const string L = "TB-UN4";
            var part = new[] { new TrailSnowPart { LengthM = 200f }, new TrailSnowPart { LengthM = 100f } };
            TrailSnowPart[] fit = TrailSnowRules.Fit(part, 450f);
            Check(math.abs(fit[0].LengthM - 300f) < 0.01f && math.abs(fit[1].LengthM - 150f) < 0.01f && part[0].LengthM == 200f, L, "a cut of 150 m: both sides grow over the gap");
            Check(TrailSnowRules.Fit(new TrailSnowPart[] { part[0], null }, 450f) == null && TrailSnowRules.Fit(new[] { new TrailSnowPart() }, 450f) == null, L, "nothing to lay");

            const string C = "TB-UN5";
            Check(TrailPressRules.IsClick(TrailPressOn.Ground, 0f, 5f, 1) && TrailPressRules.IsClick(TrailPressOn.Ground, 6f, 0.31f, 1) &&
                  TrailPressRules.IsClick(TrailPressOn.Ground, 6f, 0.3f, 40) && !TrailPressRules.IsClick(TrailPressOn.Ground, 6f, 0.31f, 2) &&
                  !TrailPressRules.IsClick(TrailPressOn.Ground, 6.5f, 0.1f, 1), C, "one sample within 6 pixels is a click at any time; from far away a slow stroke is not");
            var a = new SnapPoint { Kind = SnapKind.LiftTop, Pos = new float2(0f, 0f), Target = 0 };
            var b = new SnapPoint { Kind = SnapKind.LiftBottom, Pos = new float2(0f, 400f), Target = 0 };
            Check(TrailRules.Smooth(TrailEditRules.SnapRaw(new List<float3> { new float3(0f, 20f, 30f) }, a, b)) == null &&
                  CatTrackModeRules.SmoothCornered(TrailEditRules.SnapRaw(new List<float3> { new float3(0f, 20f, 12f) }, a, b)) == null, C, "one sample between two snaps is no trail");

            const string F = "TB-UN6";
            string sys = CtSrc("TrailSystem.cs"), edit = CtSrc("TrailSystem.Edit.cs"), tool = CtSrc("TrailStrokeToolSystem.cs"), direct = CtSrc("TrailStrokeToolSystem.Direct.cs");
            Check(sys.Contains("KeepOwnTrees(trail, step.Felled);") && edit.Contains("step.Felled.AddRange(felledTrees);") && sys.Contains("Follow(st.Felled, from, to);") &&
                  sys.Contains("Follow(step.Felled, old, e);"), F, "the glade trees of a cut and a delete stand again, also when the trail was re-created between");
            int focus = tool.IndexOf("UpdateFocus();", StringComparison.Ordinal), report = tool.IndexOf("if (CatReportIsIn)", StringComparison.Ordinal);
            Check(focus > 0 && focus < tool.IndexOf("switch (m_Mode)", StringComparison.Ordinal) && report > focus && report < tool.IndexOf("if (CatCreateInFlight)", report, StringComparison.Ordinal), F,
                  "a lost focus drops the stroke before its release is read, and a cat track's report comes before the next press");
            int now = direct.IndexOf("private void BuildReleasedNow(", StringComparison.Ordinal);
            Check(now > 0 && direct.IndexOf("DropHeld(source);", now, StringComparison.Ordinal) < direct.IndexOf("CreatePending(source)", now, StringComparison.Ordinal), F,
                  "a close drops the stroke in the hand, then builds the released one");
            Check(sys.Contains("(toolOnly && UndoTopByTool == 0)") && !sys.Substring(sys.IndexOf("static bool IsToolOp(", StringComparison.Ordinal), 290).Contains("Op.Features"), F,
                  "a right click takes back no change made in the hub");
            string plan = CtSrc("QuickRunsToolSystem.Build.cs"), planTrails = CtSrc("QuickRunsToolSystem.Trails.cs");
            int undone = plan.IndexOf("if (UndoTrail(b, out int trailPaid))", StringComparison.Ordinal);
            Check(undone > 0 && plan.IndexOf("RequestStandTrees(felled", StringComparison.Ordinal) > undone && plan.Contains("felled.AddRange(b.Felled);") &&
                  planTrails.Contains("\"planner build\", fell);"), F, "the planner's Undo asks for its trees after the deletes of the trails that felled them");
            foreach (string file in new[] { "TrailSystem.Edit.cs", "TrailSystem.Ground.cs", "TrailSystem.Joins.cs" })
            {
                string[] takes = CtSrc(file).Split(new[] { "    Snapshot snap" }, StringSplitOptions.None);
                Check(takes.Skip(1).All(t => t.Substring(0, Math.Min(t.Length, 160)).Contains(".Trail;")), F, file + ": the trail is read again after Take, which can move its open bit");
            }
        }
    }
}
