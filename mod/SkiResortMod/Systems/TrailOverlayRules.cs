// The trail tool's overlay geometry, pure (r245, DECISIONS 1094): each OverlayRenderSystem line costs about 1.65 us of our main thread
// under Mono, so the overlay draws the fewest lines that show the same picture.
//   * Keep: Douglas-Peucker in plan (xz) on an open polyline. Both ends and the forced points stay (the spine's grade-band color changes).
//   * RedrawDue: when the cached ground positions are rebuilt (BuildDrawn's rule: the trail version, every RedrawEveryFrames, the scheme).
// A projected overlay line drapes by projection: its box spans the whole terrain height (OverlayRenderSystem.FitBox, OverlayRenderSystem.cs:
// 321-356, the height range from GetBuffer :633). So only the plan error of a thinned line can show. The kept points keep their ground height.
// Test host: tests/TrailBatch (OverlayThin.cs, TB-OV1..TB-OV6).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class TrailOverlayRules
    {
        /// <summary>The plan tolerance of a thinned overlay line, as a share of the line's drawn width: a point leaves the line only while
        /// the line passes it within a tenth of its own width (0.25 m on the 2.5 m spine, 0.08 m on the 0.8 m walls).</summary>
        public const float ThinWidthShare = 0.1f;

        /// <summary>The overlay widths of a built trail (not hovered; the hovered widths are larger, so the tolerance holds for them too).</summary>
        public const float SpineWidthM = 2.5f, WallWidthM = 0.8f;

        /// <summary>The kept indices of <paramref name="pts"/> (ascending): Douglas-Peucker on xz at <paramref name="tolM"/>, both ends and
        /// every index with <c>forced[i]</c> kept (null = none). Every dropped point lies within <paramref name="tolM"/> in plan of the kept
        /// line. A tolerance of 0 or less, or under 3 points, keeps every index.</summary>
        public static int[] Keep(float3[] pts, float tolM, bool[] forced)
        {
            int n = pts == null ? 0 : pts.Length;
            var keep = new bool[n];
            if (n < 3 || !(tolM > 0f))
            {
                for (int i = 0; i < n; i++)
                    keep[i] = true;
                return Indices(keep);
            }
            keep[0] = keep[n - 1] = true;
            if (forced != null)
                for (int i = 1; i < n - 1 && i < forced.Length; i++)
                    keep[i] |= forced[i];
            // each run between two kept points first, then split at the worst point until all lie within the tolerance
            var stack = new System.Collections.Generic.List<int2>();
            int from = 0;
            for (int i = 1; i < n; i++)
            {
                if (!keep[i])
                    continue;
                if (i - from > 1)
                    stack.Add(new int2(from, i));
                from = i;
            }
            while (stack.Count > 0)
            {
                int2 s = stack[stack.Count - 1];
                stack.RemoveAt(stack.Count - 1);
                float worst = tolM;
                int at = -1;
                for (int k = s.x + 1; k < s.y; k++)
                {
                    float d = PlanDistance(pts[k], pts[s.x], pts[s.y]);
                    if (d > worst)
                    {
                        worst = d;
                        at = k;
                    }
                }
                if (at < 0)
                    continue;
                keep[at] = true;
                if (at - s.x > 1)
                    stack.Add(new int2(s.x, at));
                if (s.y - at > 1)
                    stack.Add(new int2(at, s.y));
            }
            return Indices(keep);
        }

        /// <summary>The points at the kept indices.</summary>
        public static float3[] Pick(float3[] pts, int[] keep)
        {
            var o = new float3[keep.Length];
            for (int j = 0; j < keep.Length; j++)
                o[j] = pts[keep[j]];
            return o;
        }

        /// <summary>The spine points where the grade-band color changes: point i is forced when the line into it and the line out of it differ
        /// (<paramref name="segKey"/>[i] is the key of the line from i - 1 to i; [0] unused).</summary>
        public static bool[] ColorBreaks<T>(T[] segKey) where T : System.IEquatable<T>
        {
            int n = segKey == null ? 0 : segKey.Length;
            var f = new bool[n];
            for (int i = 1; i < n - 1; i++)
                f[i] = !segKey[i].Equals(segKey[i + 1]);
            return f;
        }

        /// <summary>A built trail's wall at point <paramref name="i"/> (<paramref name="side"/> -1 left, +1 right): offset by half the width
        /// along the tangent through the neighbors (BuildDrawn's walls).</summary>
        public static float2 WallAt(TrailShape s, int i, float side)
        {
            float2 tan = SpineMath.Tangent(i > 0 ? s.Pos[i - 1] : s.Pos[i], i < s.Count - 1 ? s.Pos[i + 1] : s.Pos[i]);
            return SpineMath.Offset(s.Pos[i], tan, side * s.Width[i] * 0.5f);
        }

        /// <summary>The largest plan distance of any point of <paramref name="pts"/> from the kept line over it (the thinning's error).</summary>
        public static float MaxPlanError(float3[] pts, int[] keep)
        {
            float worst = 0f;
            for (int j = 1; j < keep.Length; j++)
                for (int k = keep[j - 1] + 1; k < keep[j]; k++)
                    worst = math.max(worst, PlanDistance(pts[k], pts[keep[j - 1]], pts[keep[j]]));
            return worst;
        }

        /// <summary>BuildDrawn's rule, shared by every cached ground position of the overlay: rebuild when the trails changed, every
        /// <paramref name="everyFrames"/> (the terrain may have moved) and when the grading scheme the colors are in changed.</summary>
        public static bool RedrawDue(int drawnVersion, int version, int drawnFrame, int frame, int everyFrames, bool drawnEu, bool eu) =>
            drawnVersion != version || frame - drawnFrame >= everyFrames || drawnEu != eu;

        /// <summary>The first raw stroke sample the overlay still draws a line to: the live shape (smoothed from the first
        /// <paramref name="rawAtLive"/> samples, ends kept by TrailRules.Smooth) ends at sample rawAtLive - 1, so the raw line goes on from
        /// there. With no live shape, every sample (1).</summary>
        public static int RawDrawFrom(bool hasLive, int rawAtLive) => hasLive && rawAtLive > 1 ? rawAtLive : 1;

        private static float PlanDistance(float3 p, float3 a, float3 b)
        {
            float2 ab = b.xz - a.xz;
            float l2 = math.lengthsq(ab);
            float t = l2 > 1e-12f ? math.saturate(math.dot(p.xz - a.xz, ab) / l2) : 0f;
            return math.distance(p.xz, a.xz + ab * t);
        }

        private static int[] Indices(bool[] keep)
        {
            int c = 0;
            for (int i = 0; i < keep.Length; i++)
                if (keep[i])
                    c++;
            var o = new int[c];
            c = 0;
            for (int i = 0; i < keep.Length; i++)
                if (keep[i])
                    o[c++] = i;
            return o;
        }
    }
}
