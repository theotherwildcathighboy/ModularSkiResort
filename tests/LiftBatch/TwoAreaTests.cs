// Two ski areas in one city: a new Welcome Sign takes the lift of a hill whose trails belong to the old one. Where-tags `two-areas/...`.
// - TA-1 the lift serves an open trail of the other area (LiftServedRule.ServesElsewhere), never with one area; a lit one keeps it
//   running to 22:00, one whose area waits for its ratings is not known
// - TA-2 such a lift is not held with its own area (LiftClosedRule.ClosedWith), and the hold keeps its game hour
// - TA-3 the trails of the lifts the new sign took follow it, a trail the other area's lifts reach stays, and none loses its service
// - TA-5 a sign goes: its trails move with their lifts to the sign those join, the rest is deleted (LiftServedRule.AreasWithoutSign)
// - TA-6 a trail without an outline, or before the lifts are known, is not judged; TA-7 a converted network goes together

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
        private const int OfNew = 0, BelowNew = 1, OfOld = 2, OfBoth = 3, BelowBoth = 4, NoLift = 5;

        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Elsewhere();
            Hold();
            Night();
            Follow();
            SignGone();
            NotJudged();
            Networks();
            s_Check = null;
        }

        private static void Check(bool cond, string where, string msg) => s_Check(cond, where, msg);

        // Run tops in reach of lift 0 only, of lift 1 only, of both, of none
        private static readonly float3 s_At0 = new float3(-100f, 250f, 200f), s_At1 = new float3(300f, 250f, 200f), s_AtBoth = new float3(125f, 250f, 100f),
            s_Away = new float3(2000f, 200f, 200f);

        /// <summary>Lift 1 reaches the top of the long trail 1; lift 0 only through trail 0, which joins it halfway down (y 800). Trail 2 leaves it
        /// above that place.</summary>
        private static Hill Fork() => new Hill(
            new[] { s_At0, s_At1, s_Away },
            new[] { Rect(-90f, 400f, 275f, 430f), Rect(290f, 100f, 330f, 600f), Rect(345f, 150f, 380f, 330f) });

        /// <summary>The fork with a trail between lift 1 and the long one: 0 joins halfway, 1 at lift 1 leads to the top of 2, 3 leaves 2 above
        /// the place where 0 joins.</summary>
        private static Hill ForkBelow() => new Hill(
            new[] { s_At0, s_At1, s_Away, s_Away },
            new[] { Rect(-90f, 400f, 275f, 430f), Rect(290f, 0f, 330f, 90f), Rect(290f, 105f, 330f, 600f), Rect(345f, 150f, 380f, 330f) });

        /// <summary>ForkBelow with a trail 4 of lift 1 beside trail 1. Lift 1 reaches its top.</summary>
        private static Hill ForkWide() => new Hill(
            new[] { s_At0, s_At1, s_Away, s_Away, s_At1 },
            new[]
            {
                Rect(-90f, 400f, 275f, 430f), Rect(290f, 0f, 330f, 90f), Rect(290f, 105f, 330f, 600f), Rect(345f, 150f, 380f, 330f),
                Rect(250f, 0f, 275f, 60f),
            });

        private sealed class Hill
        {
            public readonly List<float3> Tops;
            public readonly List<float2[]> Outlines;
            public readonly List<float[]> Heights = new List<float[]>();
            public readonly List<int> Areas = new List<int>();
            public readonly List<ElsewhereRuns> Open = new List<ElsewhereRuns>();
            public readonly LiftServedRule.RunLinks Links = new LiftServedRule.RunLinks();
            public readonly List<LiftServedRule.Chord> Chords = new List<LiftServedRule.Chord>
            {
                new LiftServedRule.Chord { A = new float2(0f, 0f), B = new float2(0f, 500f) },
                new LiftServedRule.Chord { A = new float2(250f, 0f), B = new float2(250f, 500f) },
            };
            public readonly List<LiftServedRule.Lift> Lifts = new List<LiftServedRule.Lift>();
            public readonly List<int> Root = new List<int>();

            public Hill() : this(
                new[] { s_At1, s_Away, s_At0, s_AtBoth, s_Away, s_Away },
                new[]
                {
                    Rect(290f, 100f, 330f, 200f), Rect(345f, 150f, 380f, 400f), Rect(-110f, 100f, -70f, 200f),
                    Rect(120f, -400f, 130f, -300f), Rect(-90f, 215f, 280f, 300f), Rect(2000f, 0f, 2040f, 100f),
                })
            {
                Open[NoLift] = ElsewhereRuns.None;
            }

            public Hill(float3[] tops, float2[][] outlines)
            {
                Tops = new List<float3>(tops);
                Outlines = new List<float2[]>(outlines);
                foreach (float2[] ring in Outlines)
                {
                    Areas.Add(Old);
                    Open.Add(ElsewhereRuns.Open);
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

            public ElsewhereRuns Runs(int lift, int area) =>
                LiftServedRule.ServesElsewhere(Lifts[lift], area, Chords, Tops, Areas, Open, Root);

            public bool Elsewhere(int lift, int area) => Runs(lift, area) == ElsewhereRuns.Open;

            public void Move(string areas)
            {
                string[] of = areas.Split(',');
                for (int r = 0; r < of.Length; r++)
                {
                    if (of[r] != "-1")
                        Areas[r] = int.Parse(of[r], System.Globalization.CultureInfo.InvariantCulture);
                }
                Solve();
            }

            public List<int> Follow(params bool[] ofNewSign)
            {
                var into = new List<int> { 99 };
                LiftServedRule.FollowNewSign(Tops, Links, Areas, New, Lifts, new List<bool>(ofNewSign), Chords, null, into);
                return into;
            }

            /// <summary>Per run the area it can move to when a sign goes, given the area each lift belongs to afterwards.</summary>
            public string After(params int[] liftArea) => After(null, liftArea);

            /// <summary>The same with converted networks (per run its network, -1 = none).</summary>
            public string After(List<int> networks, int[] liftArea)
            {
                var into = new List<int> { 99 };
                LiftServedRule.AreasWithoutSign(Tops, Links, Lifts, new List<int>(liftArea), Chords, null, networks, into);
                return string.Join(",", into);
            }

            public string Served()
            {
                string s = "";
                for (int r = 0; r < Root.Count; r++)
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
            for (int r = 0; r < h.Open.Count; r++)
                h.Open[r] = ElsewhereRuns.None;
            Check(!h.Elsewhere(1, New), W, "every trail closed: nothing to run for");
            h.Open[BelowNew] = ElsewhereRuns.Open;
            Check(h.Elsewhere(1, New), W, "only the trail below is open: the lift carries the way to it");
            h.Open[BelowNew] = ElsewhereRuns.None;
            h.Open[OfOld] = ElsewhereRuns.Open;
            Check(!h.Elsewhere(1, New), W, "an open trail of the other area out of this lift's reach does not count");
            h.Open[OfOld] = ElsewhereRuns.None;
            h.Open[OfBoth] = ElsewhereRuns.Open;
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
            const ElsewhereRuns None = ElsewhereRuns.None, Unknown = ElsewhereRuns.Unknown, Open = ElsewhereRuns.Open, Lit = ElsewhereRuns.OpenLit;
            bool known;
            Check(LiftClosedRule.ClosedWith(true, None, false, ref s, 1000u, out known) && known && !s.Known, W, "no trail elsewhere: held with its area, no state kept");
            Check(!LiftClosedRule.ClosedWith(true, Open, true, ref s, 2000u, out known) && known && s.Known, W, "it serves an open trail of the other area: it runs at once");
            Check(!LiftClosedRule.ClosedWith(true, None, false, ref s, 3000u, out _), W, "that trail closes: the lift runs on, the game hour starts");
            Check(!LiftClosedRule.ClosedWith(true, None, false, ref s, 3000u + LiftClosedRule.HoldFrames - 1u, out _), W, "one frame short of the hour");
            Check(LiftClosedRule.ClosedWith(true, None, false, ref s, 3000u + LiftClosedRule.HoldFrames, out _), W, "after the hour: held");
            Check(LiftClosedRule.ClosedWith(true, Lit, true, ref s, 20000u, out _) && !LiftClosedRule.ClosedWith(true, Open, true, ref s, 20000u + LiftClosedRule.HoldFrames, out _), W,
                  "open again: the same hour, as for its own area");
            Check(!LiftClosedRule.ClosedWith(false, Open, false, ref s, 40000u, out known) && known && !s.Known, W, "its own area opens: nothing to remember");
            // After a load the other area waits for its ratings: not closed, not known, no step. The first real answer is then taken at once
            Check(!LiftClosedRule.ClosedWith(true, Unknown, false, ref s, 50000u, out known) && !known && !s.Known, W, "the other area is not rated yet: not known");
            Check(!LiftClosedRule.ClosedWith(true, Open, false, ref s, 50010u, out known) && known, W, "it is rated and open: the lift never read closed");
            s = default;
            Check(LiftClosedRule.ClosedWith(true, Unknown, true, ref s, 50000u, out known) && known && !s.Known, W, "a lift closed before a new area waits for its ratings stays closed");
            s = new AreaClosedState { Known = true, Closed = true };
            Check(LiftClosedRule.ClosedWith(true, Unknown, false, ref s, 60000u, out known) && known && !s.Pending, W, "a lift with a state keeps it, no hour starts");
            // One area: the answer is the area's, over any sequence
            var one = new AreaClosedState();
            bool same = true;
            for (uint f = 0; f < 40; f++)
                same &= LiftClosedRule.ClosedWith(f % 7 < 3, None, f % 5 < 2, ref one, f * 1024u, out known) == (f % 7 < 3) && known && !one.Known;
            Check(same, W, "with one area the area's own state is the answer");
        }

        private static void Night()
        {
            const string W = "two-areas/TA-1";
            const double Sunset = 16.5;
            var h = new Hill();
            // Lift 1 is the new area's; the old area's trail at lift 0 is lit
            h.Open[OfOld] = ElsewhereRuns.OpenLit;
            Check(h.Runs(1, New) == ElsewhereRuns.Open && Close(h.Runs(1, New)) == Sunset, W, "a lit trail out of its reach: sunset");
            h.Open[OfNew] = ElsewhereRuns.Unknown;
            Check(h.Runs(1, New) == ElsewhereRuns.Open, W, "an open trail beside one that is not known: open");
            h.Open[BelowNew] = ElsewhereRuns.OpenLit;
            Check(h.Runs(1, New) == ElsewhereRuns.OpenLit && Close(h.Runs(1, New)) == SkiDayRules.NightCloseHour, W, "a lit open trail of the other area below its own: 22:00");
            Check(!LiftHoursRules.OutOfHours(19.0, Close(h.Runs(1, New))) && LiftHoursRules.OutOfHours(19.0, Close(ElsewhereRuns.Open)), W, "at 19:00 only that lift runs");
            Check(h.Runs(1, Old) == ElsewhereRuns.None, W, "its own area's lit trail is not elsewhere");
            for (int r = 0; r < h.Open.Count; r++)
                h.Open[r] = ElsewhereRuns.Unknown;
            Check(h.Runs(1, New) == ElsewhereRuns.Unknown && Close(h.Runs(1, New)) == Sunset, W, "every trail elsewhere waits for its ratings: not known");

            double Close(ElsewhereRuns runs) => SkiDayRules.CloseHourOf(LiftClosedRule.NightOf(false, runs), Sunset);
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

            // Only lift 1 serves the side trail, through the top of the long one, and that one stays: the side trail stays with it
            var fork = new Hill[] { Fork(), ForkBelow() };
            for (int f = 0; f < fork.Length; f++)
            {
                Hill g = fork[f];
                string was = g.Served();
                Check(was == (f == 0 ? "111" : "1111"), W, "fork " + f + ": every trail served before the sign, got " + was);
                List<int> took = g.Follow(false, true);
                Check(took.Count == 0, W, "fork " + f + ": no trail follows alone, got [" + string.Join(", ", took) + "]");
                foreach (int r in took)
                    g.Areas[r] = New;
                g.Solve();
                Check(g.Served() == was, W, "fork " + f + ": no trail lost its lift, got " + g.Served());
                // The hill the rule guards against: the side trail alone on the new sign has no lift
                g.Areas[g.Areas.Count - 1] = New;
                g.Solve();
                Check(g.Root[g.Areas.Count - 1] < 0, W, "fork " + f + ": the side trail alone would have none");
            }

            // Only what the side trail needs stays: the other trail of lift 1 on the same linked hill still follows
            Hill wide = ForkWide();
            string all5 = wide.Served();
            List<int> one = wide.Follow(false, true);
            Check(all5 == "11111" && one.Count == 1 && one[0] == 4, W, "the trail beside the fork follows alone, got [" + string.Join(", ", one) + "]");
            foreach (int r in one)
                wide.Areas[r] = New;
            wide.Solve();
            Check(wide.Served() == all5, W, "and no trail lost its lift, got " + wide.Served());
        }

        private static void NotJudged()
        {
            const string W = "two-areas/TA-6";
            var nan = new float3(float.NaN);
            // The first trail is just drawn: no outline yet. It and what may hang on it are not judged, so they are not deleted
            var h = new Hill();
            h.Tops[OfNew] = nan;
            string to = h.After(Old, New);
            Check(to.StartsWith("-2,-2,0,") && to.EndsWith(",-2"), W, "not listed is not 'no lift', got " + to);
            // Such a trail in another area says nothing about this one
            h.Areas[OfNew] = New;
            h.Solve();
            to = h.After(Old, New);
            Check(to.StartsWith("-2,-1,0,") && to.EndsWith(",-1"), W, "each area by itself, got " + to);
            // After a load no lift and no outline is known
            for (int r = 0; r < h.Tops.Count; r++)
                h.Tops[r] = nan;
            Check(h.After(-1, -1) == "-2,-2,-2,-2,-2,-2", W, "before the lifts are known nothing is judged, got " + h.After(-1, -1));
            Check(new Hill().After(-1, -1) == "-1,-1,-1,-1,-1,-1", W, "all judged and no lift left: every trail is deleted");
        }

        private static void Networks()
        {
            const string W = "two-areas/TA-7";
            int[] split = { Old, New };
            // The first trail of a converted network has no lift, another one has: the network stays together
            var h = new Hill();
            string to = h.After(new List<int> { -1, -1, 7, -1, -1, 7 }, split);
            Check(to.StartsWith("1,1,0,") && to.EndsWith(",0"), W, "a network goes with its trail that a lift serves, got " + to);
            h.Tops[NoLift] = new float3(float.NaN);
            to = h.After(new List<int> { -1, -1, 7, -1, -1, 7 }, split);
            Check(to.EndsWith(",0"), W, "also when one of its trails is not judged, got " + to);
            // The network pulls the side trail from the long one: the linked trails go together
            Hill fork = Fork();
            to = fork.After(new List<int> { 3, -1, 3 }, split);
            Check(to == "0,0,0", W, "a network does not cut a trail from its lift, got " + to);
            fork.Move(to);
            Check(fork.Served() == "111", W, "and none lost its lift, got " + fork.Served());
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

            // Each lift joins another sign: the side trail goes with the trail it is reached from
            Hill fork = Fork();
            string to = fork.After(Old, New);
            Check(to == "0,1,1", W, "the side trail goes with the long one to lift 1's sign, got " + to);
            fork.Move(to);
            Check(fork.Served() == "111", W, "and none lost its lift, got " + fork.Served());
            // Here the long trail goes with lift 0, which reaches it halfway: the side trail's way from lift 1 would be cut. They stay together
            Hill below = ForkBelow();
            to = below.After(Old, New);
            Check(to == "0,0,0,0", W, "the linked trails go to one sign, got " + to);
            below.Move(to);
            Check(below.Served() == "1111", W, "and none lost its lift, got " + below.Served());
            below.Move("0,1,0,0");
            Check(below.Root[3] < 0, W, "split by lift, the side trail would have none");
            Check(ForkBelow().After(-1, New) == "1,1,1,1", W, "one sign left: every trail goes to it");
        }
    }
}
