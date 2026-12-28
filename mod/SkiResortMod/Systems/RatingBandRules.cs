// The band of a whole trail from two numbers of its line: S = the steepest stretch that drops DropM, P = the steepest short pitch.
// The harder of the two limits decides. SkiSlopeClassifier (FinishBand and AddSpine, the finished trail) and TrailRules.Profile (the live
// estimate) both call it, so the drawing tooltip, the planner and the built trail follow one rule. The color of a spot of ground is not a
// trail rating: it stays SkiSlopeClassifier.BandOf. Pure and Entities-free, no allocation. Tests: tests/SlopeBatch.

namespace SkiResortMod.Systems
{
    public static class RatingBandRules
    {
        public const float DropM = 30f;      // S is measured over this much drop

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
        public static float DropGrade(float[] h, float[] d, int n, int[] open)
        {
            if (h == null || d == null || open == null || n < 2 || n > h.Length || n > d.Length || n > open.Length)
                return 0f;
            bool down = h[0] >= h[n - 1];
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
                    float run = System.Math.Abs(d[before] + (d[i] - d[before]) * t - d[from]);
                    if (run < shortest)
                        shortest = run;
                }
                while (head < tail && h[open[tail - 1]] <= hi)
                    tail--;
                open[tail++] = i;
            }
            float drop = DropM, over = shortest;
            if (float.IsInfinity(shortest))
            {
                drop = System.Math.Abs(h[0] - h[n - 1]);
                over = d[n - 1] - d[0];
            }
            return over > 0f ? drop / over : 0f;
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

        /// <summary>The trail rates easier than its steepest pitch reads as ground: the texts that show the pitch say why.</summary>
        public static bool Easier(SlopeBand band, float p) => band < SkiSlopeClassifier.BandOf(p);
    }
}
