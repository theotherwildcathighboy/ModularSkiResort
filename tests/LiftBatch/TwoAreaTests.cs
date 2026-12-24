// Two ski areas in one city: a new Welcome Sign takes the lift of a hill whose trails belong to the old one. Where-tags `two-areas/...`.
// - TA-1 the lift serves an open trail of the other area (LiftServedRule.ServesOpenElsewhere), never with one area
// - TA-2 such a lift is not held with its own area (LiftClosedRule.ClosedWith), and the hold keeps its game hour
// - TA-3 the trails of the lifts the new sign took follow it, a trail the other area's lifts reach stays, and none loses its service
// - TA-5 a sign goes: its trails move with their lifts to the sign those join, the rest is deleted (LiftServedRule.AreasWithoutSign)

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class TwoAreaTests
    {
        private const int Old = 0, New = 1;
        // The hill: lift 0 at x 0, lift 1 at x 250, both z 0 to 500. y = 1000 - 0.5 z on the outlines.
        private const int OfNew = 0, BelowNew = 1, OfOld = 2, OfBoth = 3, BelowBoth = 4, NoLift = 5, Runs = 6;

        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Elsewhere();
            Hold();
            Follow();
            SignGone();
            s_Check = null;
        }

        private static void Check(bool cond, string where, string msg) => s_Check(cond, where, msg);

        private sealed class Hill
        {
            public readonly List<float3> Tops = new List<float3>
            {
                new float3(300f, 250f, 200f), new float3(2000f, 200f, 200f), new float3(-100f, 250f, 200f),
                new float3(125f, 250f, 100f), new float3(2000f, 200f, 200f), new float3(2000f, 200f, 200f),
            };
            public readonly List<float2[]> Outlines = new List<float2[]>
            {
                Rect(290f, 100f, 330f, 200f), Rect(345f, 150f, 380f, 400f), Rect(-110f, 100f, -70f, 200f),
                Rect(120f, -400f, 130f, -300f), Rect(-90f, 215f, 280f, 300f), Rect(2000f, 0f, 2040f, 100f),
            };
            public readonly List<float[]> Heights = new List<float[]>();
            public readonly List<int> Areas = new List<int> { Old, Old, Old, Old, Old, Old };
            public readonly List<bool> Open = new List<bool> { true, true, true, true, true, false };
            public readonly LiftServedRule.RunLinks Links = new LiftServedRule.RunLinks();
            public readonly List<LiftServedRule.Chord> Chords = new List<LiftServedRule.Chord>
            {
                new LiftServedRule.Chord { A = new float2(0f, 0f), B = new float2(0f, 500f) },
                new LiftServedRule.Chord { A = new float2(250f, 0f), B = new float2(250f, 500f) },
            };
            public readonly List<LiftServedRule.Lift> Lifts = new List<LiftServedRule.Lift>();
            public readonly List<int> Root = new List<int>();

            public Hill()
            {
                foreach (float2[] ring in Outlines)
                {
                    var y = new float[ring.Length];
                    for (int k = 0; k < ring.Length; k++)
                        y[k] = 1000f - 0.5f * ring[k].y;
                    Heights.Add(y);
                }
                for (int l = 0; l < 2; l++)
                    Lifts.Add(new LiftServedRule.Lift
                    {
                        Id = new EntityRef(101 + 10 * l, 1), Base = new EntityRef(101 + 10 * l, 1), Top = new EntityRef(102 + 10 * l, 1),
                        Complete = true, Power = LiftPower.Powered, TopY = 300f, FirstChord = l, ChordCount = 1,
                    });
                Solve();
            }

            public void Solve()
            {
                Links.Build(Outlines, Heights, Areas);
                LiftServedRule.AssignLinked(Tops, Links, Lifts, Chords, new List<int>(), new List<float>(), new List<int>(), Root, new List<int>());
            }

            public bool Elsewhere(int lift, int area) =>
                LiftServedRule.ServesOpenElsewhere(Lifts[lift], area, Chords, Tops, Areas, Open, Root);

            public List<int> Follow(params bool[] ofNewSign)
            {
                var into = new List<int> { 99 };
                LiftServedRule.FollowNewSign(Tops, Links, Areas, New, Lifts, new List<bool>(ofNewSign), Chords, null, into);
                return into;
            }

            /// <summary>Per run the area it can move to when a sign goes, given the area each lift belongs to afterwards.</summary>
            public string After(params int[] liftArea)
            {
                var into = new List<int> { 99 };
                LiftServedRule.AreasWithoutSign(Tops, Links, Lifts, new List<int>(liftArea), Chords, null, into);
                return string.Join(",", into);
            }

            public string Served()
            {
                string s = "";
                for (int r = 0; r < Runs; r++)
                    s += Root[r] >= 0 ? "1" : "0";
                return s;
            }
        }

        private static float2[] Rect(float x0, float z0, float x1, float z1)
        {
            return new[] { new float2(x0, z0), new float2(x1, z0), new float2(x1, z1), new float2(x0, z1) };
        }

        private static void Elsewhere()
        {
            const string W = "two-areas/TA-1";
            var h = new Hill();
            Check(h.Served() == "111110", W, "the hill before the sign: five trails served, one with no lift, got " + h.Served());
            Check(!h.Elsewhere(0, Old) && !h.Elsewhere(1, Old), W, "one area: no lift serves another one");
            Check(h.Elsewhere(1, New), W, "the new sign has the lift, the old one its open trail");
            for (int r = 0; r < Runs; r++)
                h.Open[r] = false;
            Check(!h.Elsewhere(1, New), W, "every trail closed: nothing to run for");
            h.Open[BelowNew] = true;
            Check(h.Elsewhere(1, New), W, "only the trail below is open: the lift carries the way to it");
            h.Open[BelowNew] = false;
            h.Open[OfOld] = true;
            Check(!h.Elsewhere(1, New), W, "an open trail of the other area out of this lift's reach does not count");
            h.Open[OfOld] = false;
            h.Open[OfBoth] = true;
            LiftServedRule.Lift l = h.Lifts[1];
            l.Power = LiftPower.NoPower;
            h.Lifts[1] = l;
            Check(h.Elsewhere(1, New), W, "a power cut has its own hold");
            l.Complete = false;
            h.Lifts[1] = l;
            Check(!h.Elsewhere(1, New), W, "an unfinished lift serves nothing");
        }

        private static void Hold()
        {
            const string W = "two-areas/TA-2";
            var area = new AreaClosedState();
            Check(LiftClosedRule.Step(ref area, false, 1000u), W, "a new sign without a trail: its area reads closed at once");
            var s = new AreaClosedState();
            Check(LiftClosedRule.ClosedWith(true, false, ref s, 1000u) && !s.Known, W, "no trail elsewhere: held with its area, no state kept");
            Check(!LiftClosedRule.ClosedWith(true, true, ref s, 2000u) && s.Known, W, "it serves an open trail of the other area: it runs at once");
            Check(!LiftClosedRule.ClosedWith(true, false, ref s, 3000u), W, "that trail closes: the lift runs on, the game hour starts");
            Check(!LiftClosedRule.ClosedWith(true, false, ref s, 3000u + LiftClosedRule.HoldFrames - 1u), W, "one frame short of the hour");
            Check(LiftClosedRule.ClosedWith(true, false, ref s, 3000u + LiftClosedRule.HoldFrames), W, "after the hour: held");
            Check(LiftClosedRule.ClosedWith(true, true, ref s, 20000u) && !LiftClosedRule.ClosedWith(true, true, ref s, 20000u + LiftClosedRule.HoldFrames), W,
                  "open again: the same hour, as for its own area");
            Check(!LiftClosedRule.ClosedWith(false, true, ref s, 40000u) && !s.Known, W, "its own area opens: nothing to remember");
            // One area: the answer is the area's, over any sequence
            var one = new AreaClosedState();
            bool same = true;
            for (uint f = 0; f < 40; f++)
                same &= LiftClosedRule.ClosedWith(f % 7 < 3, false, ref one, f * 1024u) == (f % 7 < 3) && !one.Known;
            Check(same, W, "with one area the area's own state is the answer");
        }

        private static void Follow()
        {
            const string W = "two-areas/TA-3";
            var h = new Hill();
            string before = h.Served();
            List<int> moved = h.Follow(false, true);
            Check(moved.Count == 2 && moved[0] == OfNew && moved[1] == BelowNew, W,
                  "the new sign took lift 1: its trail and the one below follow, got [" + string.Join(", ", moved) + "]");
            foreach (int r in moved)
                h.Areas[r] = New;
            h.Solve();
            Check(h.Served() == before, W, "after the move every trail is served as before, got " + h.Served());
            Check(h.Elsewhere(1, New), W, "the trail both lifts reach stayed, and the new area's lift still serves it");
            Check(h.Follow(false, true).Count == 0, W, "a second look moves nothing");

            var all = new Hill();
            Check(all.Follow(true, true).Count == 5, W, "a sign that took every lift takes every served trail");
            Check(all.Follow(false, false).Count == 0, W, "a sign without a lift takes none");
            LiftServedRule.Lift l = all.Lifts[0];
            l.Power = LiftPower.NoPower;
            all.Lifts[0] = l;
            all.Solve();
            Check(all.Follow(false, true).Count == 2, W, "a power cut at the old area's lift gives none of its trails away");
        }

        private static void SignGone()
        {
            const string W = "two-areas/TA-5";
            var h = new Hill();
            string before = h.Served();
            List<int> taken = h.Follow(false, true);
            foreach (int r in taken)
                h.Areas[r] = New;
            h.Solve();
            // The sign placed by mistake goes, both lifts belong to the old sign again
            string after = h.After(Old, Old);
            Check(after == "0,0,0,0,0,-1", W, "every served trail has the old sign to go to, the one without a lift has none, got " + after);
            foreach (int r in taken)
                h.Areas[r] = Old;
            h.Solve();
            Check(taken.Count == 2 && h.Served() == before, W, "sign placed and bulldozed: the hill is as it was, no trail lost");

            var one = new Hill();
            Check(one.After(-1, -1) == "-1,-1,-1,-1,-1,-1", W, "the last sign, or no other one near the lifts: every trail is deleted, as before");
            Check(one.After(-1, New) == "1,1,-1,1,1,-1", W, "only lift 1 finds another sign: the trails out of its reach are deleted, got " + one.After(-1, New));
            string split = one.After(Old, New);
            Check(split.StartsWith("1,1,0,") && split.EndsWith(",-1"), W, "each lift joins another sign: a trail goes with the lift that serves it, got " + split);
            Check(split == "1,1,0,0,0,-1" || split == "1,1,0,0,1,-1" || split == "1,1,0,1,0,-1" || split == "1,1,0,1,1,-1", W,
                  "a trail both lifts reach goes to one of the two and is not deleted, got " + split);
            LiftServedRule.Lift l = one.Lifts[1];
            l.Power = LiftPower.NoPower;
            one.Lifts[1] = l;
            Check(one.After(-1, New) == "1,1,-1,1,1,-1", W, "a power cut does not cost a trail");
            l.Complete = false;
            one.Lifts[1] = l;
            Check(one.After(-1, New) == "-1,-1,-1,-1,-1,-1", W, "an unfinished lift holds no trail");
        }
    }
}
