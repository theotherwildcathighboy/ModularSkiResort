// Smooth lines for the planner's trails (RunsFirstRealizer.Smooth.cs: the lines of a plan, PlannerTrailRules.RoundCorners: the built
// trails). Each 4 m sample chooses between four versions of the line, from very smooth to the raw one, so a steep or blocked place keeps
// the raw line there alone. The ends stay. Engine notes: EngineNotes/RunsFirstRealizer.md. Pure and deterministic.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class LineSmoothRules
    {
        public const byte Free = 0, Blocked = 1;
        public const float SampleM = 4f;
        /// <summary>Averaging passes over the samples per version of the line: about 16, 8 and 4 m of smoothing.</summary>
        private static readonly int[] Passes = { 32, 8, 2 };
        public const float SmoothMaxM = 8f;           // no sample moves farther from the raw line
        public const float CornerDeg = 30f;           // rounded: a turn of more than this between two 8 m legs
        public const float TrackPitchMax = 0.46f, TrackClimbMax = 4f;   // a cat track's limits in the planner (RunsFirstPlanner.ConnPitchMax, ConnRiseMax)
        /// <summary>A smoothed cat track has no more climb on foot than this (m), or than the planner's own line (plus a slack that the eye does not see).</summary>
        public const float FootM = 2f;
        private const float FootSlackM = 0.3f;
        private const int SmoothRounds = 24;
        private const float LevelUp = 0.5f, LevelSlope = 0.25f;   // a refused sample steps up by LevelUp; neighbors differ by LevelSlope at most
        private const float PitchM = 30f, ClimbM = 50f, ClimbSlackM = 0.1f, PitchSlack = 0.005f, CornerPitch = 0.02f;
        private const int NearSamples = 4, SteepSamples = 10;     // the raw line may do the same this many samples away (a rounded corner turns over 40 m)

        /// <summary>The line through the even samples <paramref name="raw"/>, smoothed. <paramref name="whole"/>: everywhere, else at its sharp
        /// corners. A sample may not come onto ground the raw line does not stand on (<paramref name="ground"/>: Free, Blocked, or another class of
        /// ground), and no 30 m pitch or 50 m climb may pass both its limit and the raw line's own: near there, or with corners alone the
        /// steepest of the line (and a little more inside its rating). With <paramref name="foot"/> skiers climb no more than FootM on foot, or
        /// than on the raw line. A <paramref name="keep"/> sample keeps the raw line. Null: nothing to change.
        /// <paramref name="held"/>: the samples that kept the raw line.</summary>
        public static float2[] Smoothed(float2[] raw, bool whole, Func<float2, byte> ground, Func<float2, float> height, float pitchMax, float climbMax, out int held, bool[] keep = null,
                                        bool foot = false)
        {
            int n = raw.Length, last = Passes.Length;
            held = 0;
            var level = new float[n];
            if (!whole && !Corners(raw, level))
                return null;
            for (int i = 0; keep != null && i < n; i++)
                if (keep[i])
                    level[i] = last;
            Slope(level);
            var lines = new float2[last + 1][];
            for (int v = 0; v < last; v++)
                lines[v] = Averaged(raw, Passes[v]);
            lines[last] = raw;
            var under = new byte[n];
            for (int i = 0; i < n; i++)
                under[i] = ground(raw[i]);
            Steepness(raw, height, out float[] pitch0, out float[] climb0, out _, out _);
            pitch0 = NearMax(pitch0, whole ? SteepSamples : n);
            float more = pitch0[0] + CornerPitch;   // the way through a rounded corner is a little shorter
            if (!whole && SkiSlopeClassifier.BandOf(more) == SkiSlopeClassifier.BandOf(pitch0[0]))
                for (int i = 0; i < n; i++)
                    pitch0[i] = more;
            climb0 = NearMax(climb0, whole ? SteepSamples : n);
            float footMax = foot ? Math.Max(FootM, ClimbOf(raw, height).ClimbM + FootSlackM) : 0f;
            var at = new float2[n];
            var bad = new bool[n];
            for (int round = 0; round < SmoothRounds; round++)
            {
                for (int i = 0; i < n; i++)
                {
                    int v = Math.Min(last, (int)level[i]);
                    at[i] = v == last ? raw[i] : math.lerp(lines[v][i], lines[v + 1][i], level[i] - v);
                }
                Array.Clear(bad, 0, n);
                bool any = false;
                Steepness(at, height, out float[] pitch, out float[] climb, out int[] pitchTo, out int[] climbTo);
                for (int i = 0; i < n; i++)
                {
                    int to = math.distance(at[i], raw[i]) > SmoothMaxM || !Allowed(ground(at[i]), under, i) ? i : -1;
                    if (pitch[i] > Math.Max(pitchMax, pitch0[i] + PitchSlack))
                        to = Math.Max(to, pitchTo[i]);
                    if (climb[i] > Math.Max(climbMax, climb0[i] + ClimbSlackM))
                        to = Math.Max(to, climbTo[i]);
                    for (int k = i; k <= to; k++)
                        bad[k] = any = true;
                }
                if (!any && foot)
                {
                    TrackClimb walk = ClimbOf(at, height);
                    if (walk.ClimbM > footMax)
                        foreach (TrackClimb.Stretch s in walk.Stretches)
                        {
                            float per = 1f / Math.Max(1e-3f, SampleLength(at));
                            for (int k = Math.Max(0, (int)(s.FromM * per) - SteepSamples); k <= Math.Min(n - 1, (int)(s.ToM * per) + SteepSamples); k++)
                                bad[k] = any = true;
                        }
                }
                if (!any)
                    break;
                if (round == SmoothRounds - 1)
                    return null;
                for (int i = 0; i < n; i++)
                    if (bad[i])
                        level[i] = Math.Min(last, level[i] + LevelUp);
                Slope(level);
            }
            if (whole)
                foreach (float l in level)
                    if (l >= last - 0.5f)
                        held++;
            return at;
        }

        private static TrackClimb ClimbOf(float2[] line, Func<float2, float> height) => TrackClimbRules.OnGround(GradePath.Build(line, 2f), height);

        private static float SampleLength(float2[] p)
        {
            float sum = 0f;
            for (int i = 1; i < p.Length; i++)
                sum += math.distance(p[i - 1], p[i]);
            return sum / (p.Length - 1);
        }

        private static void Slope(float[] level)
        {
            for (int i = 1; i < level.Length; i++)
                level[i] = Math.Max(level[i], level[i - 1] - LevelSlope);
            for (int i = level.Length - 2; i >= 0; i--)
                level[i] = Math.Max(level[i], level[i + 1] - LevelSlope);
        }

        /// <summary>The samples near a sharp corner start at level 0 (the smoothest line), the others at the raw line. False without a corner.</summary>
        private static bool Corners(float2[] p, float[] level)
        {
            int n = p.Length;
            bool any = false;
            float cos = math.cos(math.radians(CornerDeg));
            for (int i = 0; i < n; i++)
                level[i] = Passes.Length;
            for (int i = 2; i + 2 < n; i++)
            {
                if (math.dot(math.normalizesafe(p[i] - p[i - 2]), math.normalizesafe(p[i + 2] - p[i])) >= cos)
                    continue;
                any = true;
                for (int k = Math.Max(0, i - NearSamples); k <= Math.Min(n - 1, i + NearSamples); k++)
                    level[k] = 0f;
            }
            for (int i = 1; i < n; i++)
                level[i] = Math.Min(level[i], level[i - 1] + LevelSlope);
            for (int i = n - 2; i >= 0; i--)
                level[i] = Math.Min(level[i], level[i + 1] + LevelSlope);
            return any;
        }

        /// <summary>Free ground is always allowed where the raw line stands on blocked ground. Else the ground must be what the raw line has
        /// within a few samples: another track's corridor may begin a little earlier or later, and nothing new is blocked.</summary>
        private static bool Allowed(byte now, byte[] under, int i)
        {
            if (now == under[i])
                return true;
            if (now == Blocked)
                return false;
            if (now == Free && under[i] == Blocked)
                return true;
            for (int k = Math.Max(0, i - NearSamples); k <= Math.Min(under.Length - 1, i + NearSamples); k++)
                if (under[k] == now)
                    return true;
            return false;
        }

        /// <summary>Per sample: the pitch down over the next 30 m and the climb over the next 50 m of the line, and where each window ends.</summary>
        private static void Steepness(float2[] p, Func<float2, float> height, out float[] pitch, out float[] climb, out int[] pitchTo, out int[] climbTo)
        {
            int n = p.Length;
            var h = new float[n];
            var s = new float[n];
            for (int i = 0; i < n; i++)
            {
                h[i] = height(p[i]);
                s[i] = i == 0 ? 0f : s[i - 1] + math.distance(p[i - 1], p[i]);
            }
            pitch = new float[n];
            climb = new float[n];
            pitchTo = new int[n];
            climbTo = new int[n];
            for (int i = 0, a = 0, b = 0; i < n; i++)
            {
                while (a < n - 1 && s[a] - s[i] < PitchM)
                    a++;
                while (b < n - 1 && s[b] - s[i] < ClimbM)
                    b++;
                pitchTo[i] = a;
                climbTo[i] = b;
                if (s[a] - s[i] >= 0.7f * PitchM)
                    pitch[i] = (h[i] - h[a]) / (s[a] - s[i]);
                climb[i] = h[b] - h[i];
            }
        }

        private static float[] NearMax(float[] v, int reach)
        {
            var o = new float[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                o[i] = v[i];
                for (int k = Math.Max(0, i - reach); k <= Math.Min(v.Length - 1, i + reach); k++)
                    o[i] = Math.Max(o[i], v[k]);
            }
            return o;
        }

        private static float2[] Averaged(float2[] p, int passes)
        {
            var q = (float2[])p.Clone();
            for (int k = 0; k < passes; k++)
            {
                float2 before = q[0];
                for (int i = 1; i + 1 < q.Length; i++)
                {
                    float2 own = q[i];
                    q[i] = 0.25f * before + 0.5f * own + 0.25f * q[i + 1];
                    before = own;
                }
            }
            return q;
        }

        /// <summary>The polyline as points about <paramref name="step"/> apart, both ends exact. Null for a line shorter than one step.</summary>
        public static float2[] Even(IReadOnlyList<float2> pts, float step)
        {
            float total = 0f;
            for (int i = 1; i < (pts?.Count ?? 0); i++)
                total += math.distance(pts[i - 1], pts[i]);
            if (!(total >= step))
                return null;
            int n = (int)math.round(total / step);
            var o = new float2[n + 1];
            int k = 0;
            float from = 0f;
            for (int i = 0; i <= n; i++)
            {
                float s = total * i / n, len = math.distance(pts[k], pts[k + 1]);
                while (k + 2 < pts.Count && from + len < s)
                {
                    from += len;
                    k++;
                    len = math.distance(pts[k], pts[k + 1]);
                }
                o[i] = math.lerp(pts[k], pts[k + 1], len > 1e-6f ? math.saturate((s - from) / len) : 0f);
            }
            o[0] = pts[0];
            o[n] = pts[pts.Count - 1];
            return o;
        }
    }
}
