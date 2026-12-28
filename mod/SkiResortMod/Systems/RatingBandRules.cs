// The band of a whole trail from two numbers of its line: S = the steepest stretch that drops DropM, P = the steepest short pitch.
// The harder of the two limits decides. SkiSlopeClassifier (FinishBand and AddSpine, the finished trail) and TrailRules.Profile (the live
// estimate) both call it, so the drawing tooltip, the planner and the built trail follow one rule. The color of a spot of ground is not a
// trail rating: it stays SkiSlopeClassifier.BandOf. Pure and Entities-free, no allocation. Tests: tests/SlopeBatch.

namespace SkiResortMod.Systems
{
    public static class RatingBandRules
    {
        public const float DropM = 30f;      // S is measured over this much drop
        /// <summary>P of a line is measured over this much length. One number for the live estimate, the suggested line and the finished
        /// trail (SkiSlopeClassifier.AddSpine), so a trail is never built harder than it read while it was drawn.</summary>
        public const float PitchM = 30f;

        // Lower limits, half-open like the ground bands. A trail with P under SkiSlopeClassifier.GradeGreen is Flat.
        public const float BlueS = 0.25f, BlackS = 0.45f, DoubleBlackS = 0.65f;
        public const float BlueP = 0.35f, BlackP = 0.60f, DoubleBlackP = 0.80f;

        /// <summary>The trail's band: the harder of the band of S and the band of P. NaN counts as 0.</summary>
        public static SlopeBand BandOf(float s, float p)
        {
            if (!(p >= SkiSlopeClassifier.GradeGreen))
                return SlopeBand.Flat;
            if (s >= DoubleBlackS || p >= DoubleBlackP)
                return SlopeBand.DoubleBlack;
            if (s >= BlackS || p >= BlackP)
                return SlopeBand.Black;
            return s >= BlueS || p >= BlueP ? SlopeBand.Blue : SlopeBand.Green;
        }

        /// <summary>S of a line: <paramref name="h"/> the heights and <paramref name="d"/> the ascending distances of its first
        /// <paramref name="n"/> points, skied from its higher end. For each point, the distance to the first place DropM lower
        /// (between two points by proportion); S = DropM / the shortest of them. A line that never drops DropM: its whole drop over its
        /// whole length. <paramref name="open"/>: scratch of at least n ints. O(n).</summary>
        public static float DropGrade(float[] h, float[] d, int n, int[] open) => DropGrade(h, d, n, open, out float _, out float _);

        /// <summary>The same with the place of that stretch: <paramref name="fromD"/> and <paramref name="toD"/> are distances along the line.</summary>
        public static float DropGrade(float[] h, float[] d, int n, int[] open, out float fromD, out float toD)
        {
            fromD = toD = 0f;
            if (h == null || d == null || open == null || n < 2 || n > h.Length || n > d.Length || n > open.Length)
                return 0f;
            float over = Shortest(h, d, n, open, h[0] >= h[n - 1], ref fromD, ref toD), drop = DropM;
            if (float.IsInfinity(over))
            {
                drop = System.Math.Abs(h[0] - h[n - 1]);
                over = d[n - 1] - d[0];
                fromD = d[0];
                toD = d[n - 1];
            }
            return over > 0f ? drop / over : 0f;
        }

        /// <summary>The shortest stretch that drops DropM when the line is skied from its first point (<paramref name="down"/>) or from its last.
        /// Infinite when none does.</summary>
        private static float Shortest(float[] h, float[] d, int n, int[] open, bool down, ref float fromD, ref float toD)
        {
            int a = down ? 0 : n - 1, step = down ? 1 : -1;   // point q of the way down = array index a + q * step
            float shortest = float.PositiveInfinity;
            // open[head .. tail): the points that have not dropped DropM yet, their heights falling. A point no higher than a later one is
            // out: the later one reaches its place sooner.
            int head = 0, tail = 0;
            for (int q = 0; q < n; q++)
            {
                int i = a + q * step;
                float hi = h[i];
                while (head < tail && h[open[head]] - hi >= DropM)
                {
                    int from = open[head++], before = i - step;
                    float t = (h[before] - (h[from] - DropM)) / (h[before] - hi);
                    float place = d[before] + (d[i] - d[before]) * t;
                    float run = System.Math.Abs(place - d[from]);
                    if (run < shortest)
                    {
                        shortest = run;
                        fromD = System.Math.Min(place, d[from]);
                        toD = System.Math.Max(place, d[from]);
                    }
                }
                while (head < tail && h[open[tail - 1]] <= hi)
                    tail--;
                open[tail++] = i;
            }
            return shortest;
        }

        /// <summary>The steepest stretch of <paramref name="window"/> m (the whole line when shorter) of a line of <paramref name="n"/> points:
        /// its grade, up or down, and its first and last point. 0 and no points for a line under 0.5 m.</summary>
        public static float SteepestWindow(float[] h, float[] d, int n, float window, out int from, out int to)
        {
            from = to = 0;
            float steepest = 0f;
            window = System.Math.Min(window, d[n - 1] - d[0]);
            int j = 0;
            for (int i = 0; i < n; i++)
            {
                if (j < i)
                    j = i;
                while (j < n - 1 && d[j] - d[i] < window - 1e-3f)
                    j++;
                float run = d[j] - d[i];
                if (run < window - 1e-3f || run <= 0.5f)
                    break;
                float g = System.Math.Abs(h[i] - h[j]) / run;
                if (g > steepest)
                {
                    steepest = g;
                    from = i;
                    to = j;
                }
            }
            return steepest;
        }

        /// <summary>The first limits past <paramref name="band"/>: a trail turns harder than it when S or P reaches one. Infinite past
        /// DoubleBlack; Flat counts as Green.</summary>
        public static void LimitsPast(SlopeBand band, out float s, out float p)
        {
            s = band <= SlopeBand.Green ? BlueS : band == SlopeBand.Blue ? BlackS : band == SlopeBand.Black ? DoubleBlackS : float.PositiveInfinity;
            p = band <= SlopeBand.Green ? BlueP : band == SlopeBand.Blue ? BlackP : band == SlopeBand.Black ? DoubleBlackP : float.PositiveInfinity;
        }

        /// <summary>The rating comes from S, a long stretch, and not from the steepest pitch: P alone would rate easier.</summary>
        public static bool DropDecides(float s, float p) => BandOf(s, p) > BandOf(0f, p);

        /// <summary>How much more drop a line takes before it rates harder than <paramref name="keep"/>, when it goes on from its last point as
        /// steep as its last <paramref name="endM"/> m (<paramref name="window"/> = the length of P). A line that goes up from its first point
        /// goes on upward: skied down, that is ground above its start. A line that has turned (up over a rise and now down, or the reverse) is
        /// skied the other way once its end passes the height of its start: S counts from there. Infinite when going on like that never turns
        /// it. The line must not rate harder than <paramref name="keep"/> yet. The same S and P as the rating, solved for the added length.
        /// <paramref name="open"/>: scratch of at least n ints. O(n), no allocation.</summary>
        public static float Budget(float[] h, float[] d, int n, SlopeBand keep, float window, float endM, int[] open)
        {
            if (h == null || d == null || open == null || n < 2 || n > h.Length || n > d.Length || n > open.Length)
                return float.PositiveInfinity;
            int e = n - 1;
            float sign = 1f;   // Fall(i) = how far point i lies above the last one when the end falls, below it when the end rises
            float Fall(int i) => sign * (h[i] - h[e]);
            float Run(int i) => d[e] - d[i];
            int back = e - 1;
            while (back > 0 && Run(back) < endM)
                back--;
            sign = h[back] >= h[e] ? 1f : -1f;
            float g = Run(back) > 0.5f ? Fall(back) / Run(back) : 0f;
            LimitsPast(keep, out float sLimit, out float pLimit);
            if (!(g > 0f) || float.IsInfinity(sLimit))
                return float.PositiveInfinity;
            float left = float.PositiveInfinity, total = Fall(0), length = Run(0);
            float turn = (sign > 0f) == (h[0] >= h[e]) ? 0f : -total;   // the drop until the line is skied the way its end goes

            // S: a point that lies f above the end reaches DropM after (DropM - f) more drop; it counts when that whole way is steep enough.
            float highest = float.NegativeInfinity;
            bool dropped = false;
            for (int i = 0; i < n; i++)
            {
                highest = System.Math.Max(highest, Fall(i));
                dropped |= highest - Fall(i) >= DropM;
                float more = DropM - Fall(i);
                if (more > 0f && more < left && Run(i) + more / g <= DropM / sLimit)
                    left = more;
            }
            // Without DropM of drop anywhere the whole line is S.
            if (!dropped && total >= sLimit * length)
                return 0f;
            if (!dropped && g > sLimit)
            {
                float more = (sLimit * length - total) / (1f - sLimit / g);
                if (total + more <= DropM && more < left)
                    left = more;
            }

            if (turn > 0f)
            {
                float from = 0f, to = 0f, way = Shortest(h, d, n, open, sign > 0f, ref from, ref to);
                if (DropM / way >= sLimit)
                    left = turn;   // the line holds a stretch past the limit already, on the side that does not count yet
                left = System.Math.Max(left, turn);
            }

            // P: over a line shorter than the window it is the whole line, then the last window of it. y = the added length.
            float first = System.Math.Max(0f, window - length);
            if (length < window)
            {
                if (total >= pLimit * length)
                    return 0f;
                if (g > pLimit)
                {
                    float y = (pLimit * length - total) / (g - pLimit);
                    if (y <= first)
                        left = System.Math.Min(left, y * g);
                }
            }
            float before = float.NaN, beforeY = 0f;   // the fall of the last window over its limit, at the added length before
            for (int i = 0; i < n; i++)
            {
                float y = window - Run(i);   // the window that starts at point i ends y past the end
                if (y < 0f && i < e && window - Run(i + 1) <= 0f)
                    continue;
                float over = g * y + Fall(i) - pLimit * window;
                if (y >= first && over >= 0f)
                {
                    float at = float.IsNaN(before) ? y : before >= 0f ? beforeY : beforeY + (y - beforeY) * before / (before - over);
                    left = System.Math.Min(left, System.Math.Max(0f, at) * g);
                    break;
                }
                before = over;
                beforeY = y;
            }
            return left;
        }

        /// <summary>The trail rates easier than its steepest pitch reads as ground: the texts that show the pitch say why.</summary>
        public static bool Easier(SlopeBand band, float p) => band < SkiSlopeClassifier.BandOf(p);
    }
}
