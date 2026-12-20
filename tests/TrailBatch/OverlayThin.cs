// The trail tool's overlay draws fewer lines for the same picture (TrailOverlayRules.cs). Cases TB-OV1..TB-OV6:
// the plan thinning of the built trails' spine and walls (tolerance, ends, grade-band breaks), the cache rule, the raw stroke past the live
// shape, and the line counts on the bench shapes of the trail tool cost measurement (INFO lines).

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void OverlayThinTests()
        {
            OverlayThinStraight();
            OverlayThinBench();
            OverlayThinEdges();
            OverlayRedrawRule();
            OverlayRawJoint();
        }

        // the COST.md bench: a stroke wandering down a 30 % face (Bench.Path, Bench.MakeTerrain's height function, analytic)
        private static float2 OvPath(float s) => new float2(7000f + 120f * math.sin(s / 170f) + 40f * math.sin(s / 37f), 9000f - s * 0.97f);

        private static float OvHeight(float2 p) =>
            800f + 0.3f * p.y + 60f * math.sin(p.x / 210f) * math.cos(p.y / 170f) + 12f * math.sin(p.x / 31f + p.y / 47f);

        private static float3 OvGround(float2 p) => new float3(p.x, OvHeight(p), p.y);

        private static List<float3> OvRaw(float lengthM, float width)
        {
            var raw = new List<float3>();
            float2 prev = OvPath(0f);
            TrailRules.AddSegment(raw, prev, prev, width);
            for (float s = 8f; s <= lengthM; s += 8f)
            {
                float2 p = OvPath(s);
                TrailRules.AddSegment(raw, prev, p, width);
                prev = p;
            }
            return raw;
        }

        /// <summary>BuildDrawn's arrays for one shape on the analytic terrain: spine, walls, the band of each line (index i: from i - 1 to i).</summary>
        private static void OvBuilt(TrailShape s, out float3[] spine, out float3[] left, out float3[] right, out byte[] band)
        {
            int n = s.Count;
            spine = new float3[n];
            left = new float3[n];
            right = new float3[n];
            band = new byte[n];
            for (int i = 0; i < n; i++)
            {
                spine[i] = OvGround(s.Pos[i]);
                left[i] = OvGround(TrailOverlayRules.WallAt(s, i, -1f));
                right[i] = OvGround(TrailOverlayRules.WallAt(s, i, 1f));
                if (i > 0)
                {
                    float run = math.distance(spine[i - 1].xz, spine[i].xz);
                    float grade = run > 0.5f ? math.abs(spine[i - 1].y - spine[i].y) / run : 0f;
                    band[i] = (byte)SkiSlopeClassifier.BandOf(grade);
                }
            }
        }

        /// <summary>Lines of one built trail: before (3 a segment) and after the thinning; checks the error and the color runs on the way.</summary>
        private static int2 OvLines(TrailShape s, string where)
        {
            OvBuilt(s, out float3[] spine, out float3[] left, out float3[] right, out byte[] band);
            float spineTol = TrailOverlayRules.ThinWidthShare * TrailOverlayRules.SpineWidthM;
            float wallTol = TrailOverlayRules.ThinWidthShare * TrailOverlayRules.WallWidthM;
            int[] ks = TrailOverlayRules.Keep(spine, spineTol, TrailOverlayRules.ColorBreaks(band));
            int[] kl = TrailOverlayRules.Keep(left, wallTol, null);
            int[] kr = TrailOverlayRules.Keep(right, wallTol, null);
            Check(TrailOverlayRules.MaxPlanError(spine, ks) <= spineTol + 1e-4f, where, $"spine error {TrailOverlayRules.MaxPlanError(spine, ks):F3} m over {spineTol} m");
            Check(TrailOverlayRules.MaxPlanError(left, kl) <= wallTol + 1e-4f && TrailOverlayRules.MaxPlanError(right, kr) <= wallTol + 1e-4f,
                  where, "a wall point lies off its thinned wall by more than the tolerance");
            Check(ks[0] == 0 && ks[ks.Length - 1] == spine.Length - 1 && kl[0] == 0 && kr[kr.Length - 1] == right.Length - 1, where, "an end dropped");
            // the color: every original line inside a kept line has the kept line's band (the drawn line takes the band of its end point)
            bool sameColor = true;
            for (int j = 1; j < ks.Length; j++)
                for (int i = ks[j - 1] + 1; i <= ks[j]; i++)
                    sameColor &= band[i] == band[ks[j]];
            Check(sameColor, where, "a thinned spine line spans two grade bands (a color change moved)");
            return new int2(3 * (spine.Length - 1), ks.Length - 1 + kl.Length - 1 + kr.Length - 1);
        }

        // TB-OV1: a straight trail (TrailRules.Line, the planner's) thins to one line per polyline; nothing on it moves
        private static void OverlayThinStraight()
        {
            TrailShape s = TrailRules.Line(new float2(0f, 0f), new float2(0f, 1000f), 30f);
            var flat = new float3[s.Count];
            for (int i = 0; i < s.Count; i++)
                flat[i] = new float3(s.Pos[i].x, 100f, s.Pos[i].y);
            int[] k = TrailOverlayRules.Keep(flat, 0.25f, null);
            Check(k.Length == 2 && k[0] == 0 && k[1] == s.Count - 1, "TB-OV1", $"a straight 1 km spine keeps {k.Length} points (want 2)");
            Check(TrailOverlayRules.MaxPlanError(flat, k) < 1e-3f, "TB-OV1", "a straight spine moved");
            var forced = new bool[s.Count];
            forced[37] = true;
            int[] k2 = TrailOverlayRules.Keep(flat, 0.25f, forced);
            Check(k2.Length == 3 && k2[1] == 37, "TB-OV1", "a forced point (a band change) is not kept");
        }

        // TB-OV2: the COST.md bench strokes at 6 m and 30 m, smoothed and built: tolerance, ends, color runs; the line counts (INFO)
        private static void OverlayThinBench()
        {
            foreach (float width in new[] { 6f, 30f })
                foreach (float lengthM in new[] { 500f, 1000f, 2000f, 4000f })
                {
                    List<float3> raw = OvRaw(lengthM, width);
                    TrailShape s = TrailRules.Smooth(raw);
                    int2 lines = OvLines(s, $"TB-OV2 {lengthM:F0}/{width:F0}");
                    Console.WriteLine($"INFO  TB-OV2 bench stroke {TrailRules.LengthM(s),5:F0} m x {width,2:F0} m: {s.Count} points, built-trail lines " +
                                      $"{lines.x} -> {lines.y} ({100f * lines.y / math.max(1, lines.x):F0} %); raw {raw.Count} samples");
                }
            TrailShape line = TrailRules.Line(new float2(5000f, 9000f), new float2(5000f, 8000f), 30f);
            int2 l2 = OvLines(line, "TB-OV2 line");
            Console.WriteLine($"INFO  TB-OV2 planner line 1 km x 30 m on the bench face: {line.Count} points, built-trail lines {l2.x} -> {l2.y}");
        }

        // TB-OV3: under 3 points, or a tolerance of 0, every point stays (the off switch)
        private static void OverlayThinEdges()
        {
            var two = new[] { new float3(0f, 0f, 0f), new float3(10f, 0f, 0f) };
            Check(TrailOverlayRules.Keep(two, 1f, null).Length == 2, "TB-OV3", "a two-point line lost a point");
            var five = new float3[5];
            for (int i = 0; i < 5; i++)
                five[i] = new float3(i * 10f, 0f, 0f);
            Check(TrailOverlayRules.Keep(five, 0f, null).Length == 5, "TB-OV3", "tolerance 0 thinned");
            Check(TrailOverlayRules.Keep(five, 0.1f, null).Length == 2, "TB-OV3", "a straight 5-point line keeps more than its ends");
            // a bump of 0.3 m: kept at 0.25 m, dropped at 0.5 m
            five[2].z = 0.3f;
            Check(TrailOverlayRules.Keep(five, 0.25f, null).Length == 3 && TrailOverlayRules.Keep(five, 0.5f, null).Length == 2, "TB-OV3",
                  "a 0.3 m bump is not kept at 0.25 m or not dropped at 0.5 m");
            // a height change alone never keeps a point (plan only: a projected line drapes by projection)
            five[2] = new float3(20f, 50f, 0f);
            Check(TrailOverlayRules.Keep(five, 0.1f, null).Length == 2, "TB-OV3", "a height-only change kept a point");
            bool[] br = TrailOverlayRules.ColorBreaks(new byte[] { 0, 1, 1, 2, 2 });
            Check(!br[0] && !br[1] && br[2] && !br[3] && !br[4], "TB-OV3", "ColorBreaks: want a break at point 2 only");

            // degenerate lines: a closed loop (first = last), repeated points, a line that runs back on itself, and the folded inner wall
            // of a 400 m trail on a 150 m bend; each keeps its ends, ascending, and every dropped point within the tolerance
            var loop = new float3[25];
            for (int i = 0; i < loop.Length; i++)
            {
                float a = 2f * math.PI * i / (loop.Length - 1);
                loop[i] = new float3(50f * math.cos(a), 0f, 50f * math.sin(a));
            }
            var dup = new[] { new float3(0f, 0f, 0f), new float3(0f, 0f, 0f), new float3(10f, 0f, 0f), new float3(10f, 0f, 0f),
                              new float3(10f, 0f, 0f), new float3(20f, 0f, 5f), new float3(20f, 0f, 5f) };
            var back = new[] { new float3(0f, 0f, 0f), new float3(30f, 0f, 0f), new float3(10f, 0f, 0f), new float3(40f, 0f, 0f) };
            var bend = new TrailShape(40);
            for (int i = 0; i < bend.Count; i++)
            {
                float a = math.PI * i / (bend.Count - 1);
                bend.Pos[i] = new float2(150f * math.cos(a), 150f * math.sin(a));
                bend.Width[i] = TrailRules.MaxWidthM;
            }
            var inner = new float3[bend.Count];
            for (int i = 0; i < bend.Count; i++)
            {
                float2 w = TrailOverlayRules.WallAt(bend, i, 1f);
                inner[i] = new float3(w.x, 0f, w.y);
            }
            foreach (var (name, pts) in new[] { ("loop", loop), ("repeated points", dup), ("run back", back), ("400 m inner wall", inner) })
            {
                int[] k = TrailOverlayRules.Keep(pts, 0.25f, null);
                bool ascending = true;
                for (int j = 1; j < k.Length; j++)
                    ascending &= k[j] > k[j - 1];
                Check(k.Length >= 2 && k[0] == 0 && k[k.Length - 1] == pts.Length - 1 && ascending &&
                      TrailOverlayRules.MaxPlanError(pts, k) <= 0.25f + 1e-4f, "TB-OV3", $"{name}: ends, order or tolerance broken");
            }
            Check(TrailOverlayRules.Keep(new float3[0], 0.25f, null).Length == 0 && TrailOverlayRules.Keep(new float3[1], 0.25f, null).Length == 1,
                  "TB-OV3", "an empty or one-point line");
        }

        // TB-OV4: the cache rule (BuildDrawn's; the live and pending shapes' ground positions follow it too)
        private static void OverlayRedrawRule()
        {
            Check(!TrailOverlayRules.RedrawDue(5, 5, 100, 219, 120, false, false), "TB-OV4", "rebuilt within 120 frames with nothing changed");
            Check(TrailOverlayRules.RedrawDue(5, 5, 100, 220, 120, false, false), "TB-OV4", "not rebuilt after 120 frames (the terrain may have moved)");
            Check(TrailOverlayRules.RedrawDue(5, 6, 100, 101, 120, false, false), "TB-OV4", "not rebuilt on a trail change");
            Check(TrailOverlayRules.RedrawDue(5, 5, 100, 101, 120, false, true), "TB-OV4", "not rebuilt on a grading scheme change");
            Check(TrailOverlayRules.RedrawDue(-1, 0, 0, 0, 120, false, false), "TB-OV4", "the first frame after a load or an open does not build");
            // the wiring: BuildDrawn runs on the rule and bumps the epoch, a cached shape is reused only for the same object in the same
            // epoch, and a close drops every cache (the next open samples the ground again after any other tool moved it)
            string tool = File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems", "TrailStrokeToolSystem.cs"));
            Check(tool.Contains("if (TrailOverlayRules.RedrawDue(") && tool.Contains("m_DrawnEpoch++;") &&
                  tool.Contains("ReferenceEquals(cache.Src, s) && cache.Epoch == m_DrawnEpoch") &&
                  tool.Contains("m_LiveLines = m_DragLines = m_ParkLines = null;") && tool.Contains("m_PendingLines.Clear();"),
                  "TB-OV4", "the shape caches no longer follow BuildDrawn's rule, or a close keeps them");
        }

        // TB-OV5, TB-OV6: the raw stroke is drawn only past the live shape; the live shape ends exactly on the sample the raw line goes on
        // from (no gap, no double line at the joint), for the bench strokes and with a start pin
        private static void OverlayRawJoint()
        {
            Check(TrailOverlayRules.RawDrawFrom(false, 300) == 1, "TB-OV5", "no live shape: the whole raw stroke draws");
            Check(TrailOverlayRules.RawDrawFrom(true, 300) == 300, "TB-OV5", "live shape of 300 samples: the raw line starts at sample 299 -> 300");
            Check(TrailOverlayRules.RawDrawFrom(true, 0) == 1 && TrailOverlayRules.RawDrawFrom(true, 1) == 1, "TB-OV5", "a 0 / 1 sample live shape");
            foreach (float width in new[] { 6f, 30f })
            {
                List<float3> raw = OvRaw(2000f, width);
                for (int at = 10; at <= raw.Count; at += 97)
                {
                    List<float3> head = raw.GetRange(0, at);
                    var pin = new SnapPoint { Kind = SnapKind.LiftTop, Pos = head[0].xy + new float2(3f, 2f), Target = -1 };
                    foreach (SnapPoint start in new[] { SnapPoint.None(float2.zero), pin })
                    {
                        TrailShape live = TrailRules.Smooth(TrailEditRules.SnapRaw(head, start, SnapPoint.None(float2.zero)));
                        if (live == null)
                            continue;
                        int from = TrailOverlayRules.RawDrawFrom(true, at);
                        float gap = math.distance(live.Pos[live.Count - 1], raw[from - 1].xy);
                        Check(gap < 1e-3f, "TB-OV6", $"{width:F0} m, {at} samples, pin {start.Kind}: the live shape ends {gap:F3} m from the raw line's start");
                    }
                }
            }
            List<float3> r5 = OvRaw(4000f, 6f);
            Console.WriteLine($"INFO  TB-OV6 raw stroke lines at 5.2 km / 6 m: {r5.Count - 1} -> at most the samples since the last live rebuild " +
                              $"(every 6 frames; {math.ceil(6f * 8f / (6f * TrailRules.StrokeStepShare)):F0} at 8 m a frame)");
        }
    }
}
