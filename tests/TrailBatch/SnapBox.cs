// TB-SB: the trail tool's snap calls skip the trails out of reach with TrailBox (the same answer as the full scan), and a spine hit
// takes its point from the segment found by DistanceToSpine (the same point as the arc-length lookup, no arc table per hit).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void SnapBoxTests()
        {
            var rng = new System.Random(252);
            int cases = 0, bad = 0, spine = 0, ends = 0, lifts = 0, none = 0, badPoint = 0;
            float worstPoint = 0f;
            for (int layout = 0; layout < 60; layout++)
            {
                var shapes = new List<TrailShape>();
                int n = 3 + rng.Next(25);
                for (int t = 0; t < n; t++)
                    shapes.Add(SbShape(rng));
                shapes.Add(null);   // an unknown entry is never skipped
                var tops = new List<float2>();
                var bottoms = new List<float2>();
                for (int l = 0; l < 12; l++)
                {
                    tops.Add(SbNear(rng, shapes[rng.Next(n)]));
                    bottoms.Add(SbNear(rng, shapes[rng.Next(n)]));
                }
                List<TrailBox> boxes = TrailBox.Of(shapes);
                for (int c = 0; c < 120; c++)
                {
                    // a cursor near a random spine point (most cases are in reach of something), or anywhere on the map
                    float2 p = SbPoint(rng);
                    TrailShape near = shapes[rng.Next(n)];
                    if (rng.NextDouble() < 0.7)
                        p = near.Pos[rng.Next(near.Count)] + new float2((float)rng.NextDouble() * 80f - 40f, (float)rng.NextDouble() * 80f - 40f);
                    int self = rng.NextDouble() < 0.3 ? rng.Next(n) : -1;
                    float w = rng.NextDouble() < 0.3 ? -1f : 6f + (float)rng.NextDouble() * 60f;
                    for (int mode = 0; mode < 3; mode++)
                    {
                        SnapPoint a, b;
                        if (mode == 0)
                        {
                            a = TrailEditRules.SnapStart(p, tops, shapes, self, w);
                            b = TrailEditRules.SnapStart(p, tops, shapes, self, w, boxes);
                        }
                        else if (mode == 1)
                        {
                            a = TrailEditRules.SnapEnd(p, bottoms, shapes, self, w);
                            b = TrailEditRules.SnapEnd(p, bottoms, shapes, self, w, boxes);
                        }
                        else
                        {
                            bool start = rng.NextDouble() < 0.5;
                            a = TrailEditRules.Held(p, start, tops, bottoms, shapes, self);
                            b = TrailEditRules.Held(p, start, tops, bottoms, shapes, self, boxes);
                        }
                        cases++;
                        if (!SbSame(a, b))
                            bad++;
                        if (a.Kind == SnapKind.TrailSpine)
                        {
                            spine++;
                            TrailShape host = shapes[a.Target];
                            float2 viaArc = TrailRules.PointAt(host.Pos, TrailRules.Arc(host.Pos), a.AtM);
                            float err = math.distance(viaArc, a.Pos);
                            worstPoint = math.max(worstPoint, err);
                            if (!(err <= 1e-3f))
                                badPoint++;
                        }
                        else if (a.Kind == SnapKind.TrailStart || a.Kind == SnapKind.TrailEnd)
                            ends++;
                        else if (a.OnLift)
                            lifts++;
                        else
                            none++;
                    }
                    // the same on the trail-only call both ways, hold true and false
                    foreach (bool hold in new[] { false, true })
                    {
                        SnapPoint a = TrailEditRules.SnapToTrail(p, shapes, self, hold, w);
                        SnapPoint b = TrailEditRules.SnapToTrail(p, shapes, self, hold, w, boxes);
                        cases++;
                        if (!SbSame(a, b))
                            bad++;
                    }
                }
            }
            Check(bad == 0, "TB-SB1", $"boxes give the full scan's answer: {cases} cases ({spine} spine, {ends} end, {lifts} lift, {none} none), {bad} differ");
            Check(spine > 500 && ends > 200 && lifts > 50 && none > 500, "TB-SB1", $"the cases cover every answer kind ({spine} spine, {ends} end, {lifts} lift, {none} none)");
            Check(badPoint == 0, "TB-SB2", $"a spine hit's point equals the arc-length point within 1e-3 m: {spine} hit(s), worst {worstPoint:E2} m, {badPoint} off");

            // a stale list (the count differs from the trails) is ignored, never trusted
            var two = new List<TrailShape> { TrailRules.Line(new float2(0f, 0f), new float2(100f, 0f), 20f), TrailRules.Line(new float2(0f, 500f), new float2(100f, 500f), 20f) };
            List<TrailBox> one = TrailBox.Of(new List<TrailShape> { two[0] });
            SnapPoint viaStale = TrailEditRules.SnapToTrail(new float2(50f, 505f), two, -1, false, -1f, one);
            Check(viaStale.Snapped && viaStale.Target == 1, "TB-SB3", "a box list of the wrong length is not used (the second trail is still found)");

            // a moved shape needs a rebuilt box: the rebuild follows the edit
            TrailShape moved = TrailRules.Line(new float2(1000f, 1000f), new float2(1100f, 1000f), 20f);
            var list = new List<TrailShape> { moved };
            List<TrailBox> bx = TrailBox.Of(list);
            Check(!TrailEditRules.SnapToTrail(new float2(50f, 5f), list, -1, false, -1f, bx).Snapped, "TB-SB3", "a trail far from the cursor is out of reach");
            list[0] = TrailRules.Line(new float2(0f, 0f), new float2(100f, 0f), 20f);
            TrailBox.Of(list, bx);
            Check(TrailEditRules.SnapToTrail(new float2(50f, 5f), list, -1, false, -1f, bx).Snapped, "TB-SB3", "after the boxes are rebuilt for the edited list the trail is found");
        }

        private static bool SbSame(SnapPoint a, SnapPoint b) =>
            a.Kind == b.Kind && a.Target == b.Target && a.Pos.Equals(b.Pos) && a.AtM == b.AtM && a.DistanceM == b.DistanceM && a.HostWidthM == b.HostWidthM;

        private static float2 SbNear(System.Random rng, TrailShape s) => s.Pos[rng.Next(s.Count)] + new float2((float)rng.NextDouble() * 80f - 40f, (float)rng.NextDouble() * 80f - 40f);

        private static float2 SbPoint(System.Random rng) => new float2((float)rng.NextDouble() * 1500f - 750f, (float)rng.NextDouble() * 1500f - 750f);

        /// <summary>A wandering trail of 2..14 points (sometimes a doubled point), widths 6..60 m, over a 1.5 km map.</summary>
        private static TrailShape SbShape(System.Random rng)
        {
            int n = 2 + rng.Next(13);
            var s = new TrailShape(n);
            float2 at = SbPoint(rng);
            float2 dir = math.normalize(new float2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) + new float2(1e-3f, 0f));
            for (int i = 0; i < n; i++)
            {
                s.Pos[i] = at;
                s.Width[i] = 6f + (float)rng.NextDouble() * 54f;
                float a = ((float)rng.NextDouble() - 0.5f) * 1.2f;
                dir = new float2(dir.x * math.cos(a) - dir.y * math.sin(a), dir.x * math.sin(a) + dir.y * math.cos(a));
                if (!(i > 0 && rng.NextDouble() < 0.05))
                    at += dir * (10f + (float)rng.NextDouble() * 90f);
            }
            return s;
        }
    }
}
