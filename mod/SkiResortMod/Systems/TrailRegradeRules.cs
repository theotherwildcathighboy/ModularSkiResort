// Regrading a built trail to an easier rating: the new line of its middle and the new ground across its width.
//   * The line (RegradeLine) changes only where RatingBandRules reads too steep, with a run-in and run-out. Both ends stay.
//   * The ground (TrailRegrade.Solve): the trail keeps its side slope and moves up or down with its middle. A cat track is cut level instead.
//   * Buildings, cat tracks and roads keep their ground (RegradeLimits), and so does another run whose rating would change. The result is
//     rated on the new ground, in the heightmap's own steps.
// Pure file: System, Unity.Mathematics and the rater, no Entities, no Unity API, no log: a worker runs it. Tests: tests/TrailBatch.
// Engine notes: EngineNotes/TrailRegrade.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why a trail gets no regrade.</summary>
    public enum RegradeRefusal : byte
    {
        None,
        NotHarder,   // it rates no harder than the target already
        EndToEnd,    // even from end to end it is steeper than the target allows
        TooClose,    // from end to end it is so close under the limit that no line keeps the rating
        TooDeep,     // more than MaxDepthM of cut or fill
        Lot,         // a building holds ground that has to move
        Run,         // another run, a road or a snow shed holds ground that has to move
        Guard,       // GradeGuards.Check on the new ground (RegradeResult.Guard)
        TooLarge,    // the ground is over GradeRaster.MaxTexels
        StillHard,   // the new ground does not get the rating
    }

    /// <summary>The two limits of a line: S (a stretch that drops RatingBandRules.DropM) and P (a stretch of RatingBandRules.PitchM).</summary>
    public struct RegradeLimit
    {
        public float S, P;

        /// <summary>The upper limits of a rating. False: no trail can be brought to it (Flat) or it has no limit (DoubleBlack).</summary>
        public static bool Of(SlopeBand band, out RegradeLimit limit)
        {
            limit = default;
            switch (band)
            {
                case SlopeBand.Green: limit = new RegradeLimit { S = RatingBandRules.BlueS, P = RatingBandRules.BlueP }; return true;
                case SlopeBand.Blue: limit = new RegradeLimit { S = RatingBandRules.BlackS, P = RatingBandRules.BlackP }; return true;
                case SlopeBand.Black: limit = new RegradeLimit { S = RatingBandRules.DoubleBlackS, P = RatingBandRules.DoubleBlackP }; return true;
                default: return false;
            }
        }
    }

    /// <summary>The ground that stays: under a building's lot and inside a held outline (another run, a road) nothing moves, and beside them a
    /// change may grow by 1 m per <see cref="RunM"/> of distance.</summary>
    public sealed class RegradeLimits
    {
        public const float RunM = 2f;

        private readonly GradeLots m_Lots;
        private readonly IList<float2[]> m_Runs;
        private readonly float4[] m_Boxes;
        private readonly float m_MarginM;     // a texel's diagonal: a changed texel moves the ground that far around it

        public RegradeLimits(GradeMap map, List<GradeObstacles.Lot> lots, IList<float2[]> held)
        {
            m_MarginM = math.length(map.Cell);
            m_Lots = GradeLots.Of(map, lots);
            m_Runs = held;
            m_Boxes = new float4[held?.Count ?? 0];
            for (int k = 0; k < m_Boxes.Length; k++)
            {
                float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
                foreach (float2 p in m_Runs[k])
                {
                    lo = math.min(lo, p);
                    hi = math.max(hi, p);
                }
                m_Boxes[k] = new float4(lo, hi);
            }
        }

        /// <summary>How far the ground at <paramref name="p"/> may move, up to <paramref name="want"/>. <paramref name="run"/>: a held
        /// outline sets the limit, not a lot.</summary>
        public float At(float2 p, float want, out bool run)
        {
            run = false;
            float m = want;
            if (m_Lots != null)
                m = math.min(m, m_Lots.NearM(p) / RunM);
            for (int k = 0; k < m_Boxes.Length && m > 0f; k++)
            {
                float reach = m * RunM + m_MarginM;
                if (math.any(p < m_Boxes[k].xy - reach) || math.any(p > m_Boxes[k].zw + reach))
                    continue;
                float d = Distance(m_Runs[k], p) - m_MarginM;
                if (d < m * RunM)
                {
                    m = math.max(0f, d / RunM);
                    run = true;
                }
            }
            return m;
        }

        /// <summary>The distance to the outline, 0 inside it.</summary>
        private static float Distance(float2[] ring, float2 p)
        {
            if (RingMath.Inside(ring, p))
                return 0f;
            float best = float.PositiveInfinity;
            for (int k = 0; k < ring.Length; k++)
                best = math.min(best, RingMath.SegDistance(p, ring[k], ring[(k + 1) % ring.Length]));
            return best;
        }
    }

    /// <summary>The new line of a trail's middle.</summary>
    public sealed class RegradeLine
    {
        /// <summary>The stretches it touches come out at this share of the limit, so the heightmap's steps and the next snow keep the rating.</summary>
        public const float Aim = 0.92f;
        /// <summary>The aim when Aim finds no line or one that is too deep. Just under Trip.</summary>
        private const float NearAim = 0.965f;
        /// <summary>From this share of the limit on, a mean without an answer is TooClose.</summary>
        private const float CloseMean = 0.9f;
        /// <summary>A stretch counts as too steep from this share of the limit on.</summary>
        private const float Trip = 0.97f;
        private const int MaxPasses = 40;

        /// <summary>The new heights at the points of the line.</summary>
        public float[] Y;
        public RegradeRefusal Refusal;
        /// <summary>The deepest cut or fill the target needs (also of a refused TooDeep).</summary>
        public float DepthM;
        /// <summary>The point that refuses (Lot, Run, TooDeep: the deepest), else -1.</summary>
        public int At = -1;
        public int Passes;

        /// <summary>Solves the line over the ground <paramref name="g"/> at the distances <paramref name="d"/> (the points of
        /// TrailRules.SpineOf). <paramref name="room"/>: how far each point may move (null = anywhere). <paramref name="heldByRun"/>: what sets
        /// that limit. <paramref name="ease"/> (1 or less) makes the aim gentler: the later tries of TrailRegrade.Solve.
        /// <paramref name="endM"/>: so much of the line stays at both ends.</summary>
        public static RegradeLine Solve(float[] g, float[] d, RegradeLimit limit, float maxDepthM, float[] room = null, bool[] heldByRun = null, float ease = 1f, float endM = 0f)
        {
            RegradeLine line = Pass(g, d, limit, maxDepthM, room, heldByRun, ease, endM);
            if (line.Refusal == RegradeRefusal.EndToEnd || line.Refusal == RegradeRefusal.TooDeep)
            {
                RegradeLine near = Pass(g, d, limit, maxDepthM, room, heldByRun, NearAim / Aim, endM);
                if (near.Refusal == RegradeRefusal.None || line.Refusal == RegradeRefusal.EndToEnd)
                    line = near;
            }
            if (line.Refusal == RegradeRefusal.EndToEnd || line.Refusal == RegradeRefusal.StillHard)
                line.Refusal = NoAnswer(g, d, limit);
            return line;
        }

        /// <summary>The least cut or fill that gets the rating with no depth limit and nothing in the way.</summary>
        public static float NeedM(float[] g, float[] d, RegradeLimit limit, float endM) =>
            Pass(g, d, limit, float.PositiveInfinity, null, null, NearAim / Aim, endM).DepthM;

        /// <summary>Why no line gets the rating, from the trail's mean: over the limit, close under it, or neither.</summary>
        public static RegradeRefusal NoAnswer(float[] g, float[] d, RegradeLimit limit)
        {
            int n = g.Length;
            float mean = math.abs(g[0] - g[n - 1]) / math.max(0.5f, d[n - 1] - d[0]);
            return mean >= limit.S ? RegradeRefusal.EndToEnd : mean >= CloseMean * limit.S ? RegradeRefusal.TooClose : RegradeRefusal.StillHard;
        }

        private static RegradeLine Pass(float[] g, float[] d, RegradeLimit limit, float maxDepthM, float[] room, bool[] heldByRun, float ease, float endM)
        {
            int n = g.Length;
            var line = new RegradeLine { Y = (float[])g.Clone() };
            var cap = new float[n - 1];          // the limit of each step, +inf = not touched yet
            for (int k = 0; k < n - 1; k++)
                cap[k] = float.PositiveInfinity;
            var step = new float[n - 1];         // the height each step may gain or lose
            int first = 0, last = n - 1;          // the points between them may move
            while (first < n - 1 && d[first + 1] - d[0] <= endM)
                first++;
            while (last > 0 && d[n - 1] - d[last - 1] <= endM)
                last--;
            float[] lo = new float[n], hi = new float[n], up = new float[n], down = new float[n], work = new float[n];
            var open = new int[n];
            for (int pass = 0; ; pass++)
            {
                line.Passes = pass;
                bool more = false;
                float aimS = Aim * ease * limit.S, aimP = Aim * ease * limit.P;
                if (!Mark(line.Y, d, n, limit, aimS, aimP, cap, open, ref more))
                    return line;                 // nothing is too steep any more
                if (pass >= MaxPasses)
                {
                    line.Refusal = RegradeRefusal.StillHard;
                    return line;
                }
                if (!more)
                {
                    // Every steep stretch has its limit already: rounding the corners cost a little. Take all of them a bit gentler.
                    ease *= 0.98f;
                    aimS *= 0.98f;
                    for (int k = 0; k < n - 1; k++)
                        cap[k] *= 0.98f;
                }
                if (!Bounds(g, Steps(g, d, cap, aimS, step, first, last), null, first, last, lo, hi, out int _))
                {
                    // Nothing in between gives way: every step takes the limit.
                    for (int k = 0; k < n - 1; k++)
                        cap[k] = math.min(cap[k], aimS);
                    if (!Bounds(g, Steps(g, d, cap, aimS, step, first, last), null, first, last, lo, hi, out int _))
                    {
                        line.Refusal = RegradeRefusal.EndToEnd;
                        return line;
                    }
                }
                if (room != null && !Bounds(g, step, room, first, last, lo, hi, out int held))
                {
                    line.At = held;
                    line.Refusal = heldByRun != null && heldByRun[held] ? RegradeRefusal.Run : RegradeRefusal.Lot;
                    return line;
                }
                Envelopes(g, step, up, down);
                line.DepthM = 0f;
                for (int k = 0; k < n; k++)
                {
                    line.Y[k] = math.clamp(0.5f * (up[k] + down[k]), lo[k], hi[k]);
                    float move = math.abs(line.Y[k] - g[k]);
                    if (move > line.DepthM)
                    {
                        line.DepthM = move;
                        line.At = k;
                    }
                }
                if (line.DepthM > maxDepthM)
                {
                    line.Refusal = RegradeRefusal.TooDeep;
                    return line;
                }
                line.At = -1;
                Round(line.Y, g, room, work);
            }
        }

        /// <summary>The height each step may gain or lose: its limit, or where nothing is too steep as much as the target allows, and as much as
        /// the ground does already. The steps up to <paramref name="first"/> and from <paramref name="last"/> on stay as they are.</summary>
        private static float[] Steps(float[] g, float[] d, float[] cap, float aimS, float[] step, int first, int last)
        {
            for (int k = 0; k < step.Length; k++)
            {
                float run = d[k + 1] - d[k];
                step[k] = float.IsInfinity(cap[k]) || k < first || k >= last ? math.max(aimS * run, math.abs(g[k + 1] - g[k])) : cap[k] * run;
            }
            return step;
        }

        /// <summary>Gives every step of a stretch that is too steep its limit. False when there is none. <paramref name="more"/>: a step got a
        /// lower limit than it had.</summary>
        private static bool Mark(float[] y, float[] d, int n, RegradeLimit limit, float aimS, float aimP, float[] cap, int[] open, ref bool more)
        {
            bool any = false;
            float window = math.min(RatingBandRules.PitchM, d[n - 1] - d[0]);
            int j = 0;
            for (int i = 0; i < n; i++)
            {
                while (j < n - 1 && d[j] - d[i] < window - 1e-3f)
                    j++;
                float run = d[j] - d[i];
                if (run < window - 1e-3f || run <= 0.5f)
                    break;
                if (math.abs(y[i] - y[j]) / run >= Trip * limit.P)
                {
                    any = true;
                    Cap(cap, i, j, aimP, ref more);
                }
            }
            // S as RatingBandRules.DropGrade reads it: from each point to the first place DropM lower, skied from the higher end
            bool fwd = y[0] >= y[n - 1];
            int a = fwd ? 0 : n - 1, s = fwd ? 1 : -1, head = 0, tail = 0;
            bool drops = false;
            for (int q = 0; q < n; q++)
            {
                int i = a + q * s;
                while (head < tail && y[open[head]] - y[i] >= RatingBandRules.DropM)
                {
                    int from = open[head++], before = i - s;
                    drops = true;
                    float t = (y[before] - (y[from] - RatingBandRules.DropM)) / (y[before] - y[i]);
                    float run = math.abs(d[before] + (d[i] - d[before]) * t - d[from]);
                    if (RatingBandRules.DropM / run >= Trip * limit.S)
                    {
                        any = true;
                        Cap(cap, math.min(from, i), math.max(from, i), aimS, ref more);
                    }
                }
                while (head < tail && y[open[tail - 1]] <= y[i])
                    tail--;
                open[tail++] = i;
            }
            if (!drops && math.abs(y[0] - y[n - 1]) / math.max(0.5f, d[n - 1] - d[0]) >= limit.S)
            {
                any = true;
                Cap(cap, 0, n - 1, aimS, ref more);
            }
            return any;
        }

        private static void Cap(float[] cap, int from, int to, float grade, ref bool more)
        {
            for (int k = from; k < to; k++)
            {
                if (cap[k] > grade * 1.0001f)
                {
                    cap[k] = grade;
                    more = true;
                }
            }
        }

        /// <summary>The lowest and the highest line the held points leave (those up to
        /// <paramref name="first"/> and from <paramref name="last"/> on; a point with <paramref name="room"/> may leave its
        /// ground that far). False when no line fits; <paramref name="at"/> = the point with the least room there.</summary>
        private static bool Bounds(float[] g, float[] step, float[] room, int first, int last, float[] lo, float[] hi, out int at)
        {
            int n = g.Length;
            for (int k = 0; k < n; k++)
            {
                float r = k <= first || k >= last ? 0f : room == null || room[k] >= TrailRegrade.MaxDepthM ? float.PositiveInfinity : room[k];
                lo[k] = g[k] - r;
                hi[k] = g[k] + r;
            }
            for (int k = 1; k < n; k++)
            {
                lo[k] = math.max(lo[k], lo[k - 1] - step[k - 1]);
                hi[k] = math.min(hi[k], hi[k - 1] + step[k - 1]);
            }
            for (int k = n - 2; k >= 0; k--)
            {
                lo[k] = math.max(lo[k], lo[k + 1] - step[k]);
                hi[k] = math.min(hi[k], hi[k + 1] + step[k]);
            }
            float worst = 0f, tightest = float.PositiveInfinity;
            for (int k = 0; k < n; k++)
                worst = math.max(worst, lo[k] - hi[k]);
            at = -1;
            if (worst <= 0.001f)
                return true;
            at = n / 2;
            for (int k = 1; k < n - 1 && room != null; k++)
            {
                if (lo[k] - hi[k] >= 0.5f * worst && room[k] < tightest)
                {
                    tightest = room[k];
                    at = k;
                }
            }
            return false;
        }

        /// <summary>The lowest line over the ground and the highest line under it, both within the steps. The middle of the two leaves the
        /// ground by the least that a line within the steps can.</summary>
        private static void Envelopes(float[] g, float[] step, float[] up, float[] down)
        {
            int n = g.Length;
            Array.Copy(g, up, n);
            Array.Copy(g, down, n);
            for (int k = 1; k < n; k++)
            {
                up[k] = math.max(up[k], up[k - 1] - step[k - 1]);
                down[k] = math.min(down[k], down[k - 1] + step[k - 1]);
            }
            for (int k = n - 2; k >= 0; k--)
            {
                up[k] = math.max(up[k], up[k + 1] - step[k]);
                down[k] = math.min(down[k], down[k + 1] + step[k]);
            }
        }

        private const int RoundPasses = 12, RoundReach = 8;

        /// <summary>Rounds the line's corners, only where it left the ground, and fades that out at both ends of each changed stretch.</summary>
        private static void Round(float[] y, float[] g, float[] room, float[] work)
        {
            int n = y.Length;
            float[] share = Shares(y, g, 0.02f, RoundReach);
            for (int pass = 0; pass < RoundPasses; pass++)
            {
                for (int k = 1; k < n - 1; k++)
                    work[k] = 0.25f * y[k - 1] + 0.5f * y[k] + 0.25f * y[k + 1];
                for (int k = 1; k < n - 1; k++)
                {
                    y[k] = math.lerp(y[k], work[k], share[k]);
                    if (room != null)
                        y[k] = math.clamp(y[k], g[k] - room[k], g[k] + room[k]);
                }
            }
        }

        /// <summary>1 inside each stretch where the line is more than <paramref name="fromM"/> off its ground, 0 outside, rising over
        /// <paramref name="reach"/> points on the inside.</summary>
        public static float[] Shares(float[] y, float[] g, float fromM, int reach)
        {
            int n = y.Length;
            var share = new float[n];
            int since = 0;
            for (int k = 0; k < n; k++)
            {
                since = math.abs(y[k] - g[k]) > fromM ? since + 1 : 0;
                share[k] = math.min(1f, since / (float)reach);
            }
            since = 0;
            for (int k = n - 1; k >= 0; k--)
            {
                since = math.abs(y[k] - g[k]) > fromM ? since + 1 : 0;
                share[k] = math.min(share[k], since / (float)reach);
            }
            return share;
        }
    }

    /// <summary>What a regrade reads. All of it belongs to the solve once passed to it.</summary>
    public sealed class RegradeInput
    {
        public GradeMap Map;
        public TrailShape Shape;
        /// <summary>The trail's outline, as the rater reads it (RunSourceRules.TrailRing).</summary>
        public float2[] Ring;
        public SlopeBand Target;
        /// <summary>The base terrain height at a world point (xz used).</summary>
        public Func<float3, float> Height;
        /// <summary>Lots, lift lines, towers, the land outside the city, and the outlines of the other runs with their center lines. Their ground
        /// may move as long as they keep their rating.</summary>
        public GradeObstacles Obstacles = new GradeObstacles();
        /// <summary>The outlines whose ground stays in any case: cat tracks, roads, snow sheds.</summary>
        public List<float2[]> Held = new List<float2[]>();
        /// <summary>Height knows the whole ground of this outline (null: of any). Another run it does not know keeps its ground.</summary>
        public Func<float2[], bool> Covers;
        public Func<int, int, bool> IsWet;
        /// <summary>The rater's lattice, as GradeSolveInput.</summary>
        public double2 RateOrigin;
        public float RateTexel;
        public GradeCancel Cancel;
    }

    public sealed class RegradeResult
    {
        public bool Canceled;
        public RegradeRefusal Refusal;
        public GradeGuardKind Guard;
        /// <summary>The place a refusal names, else default.</summary>
        public float2 At;
        /// <summary>The middle of the trail: points, distances, the ground now and the new height.</summary>
        public SpineLine Spine;
        public float[] Ground, Y;
        /// <summary>Half the width that moves with the middle, at those points: the trail's own, up to TrailRegrade.MaxHalfM.</summary>
        public float[] Half;
        /// <summary>The new ground, written by TrackBed. Null for a refusal before it.</summary>
        public GradeRaster Raster;
        /// <summary>The meters of trail that change.</summary>
        public float LengthM;
        /// <summary>The deepest cut or fill. Of a refused TooDeep: what the target would need.</summary>
        public float DepthM;
        /// <summary>The rating of the new ground (DoubleBlack until it is rated).</summary>
        public SlopeBand Band;
        public float S, P;
        public double LineMs, GroundMs, RateMs, TotalMs;

        public float EarthM3 => Raster == null ? 0f : Raster.CutM3 + Raster.FillM3;
        public bool Ok => !Canceled && Refusal == RegradeRefusal.None && Raster != null;
    }

    public static class TrailRegrade
    {
        /// <summary>The deepest cut and the highest fill. Deeper earthworks are no regrade.</summary>
        public const float MaxDepthM = 12f;
        /// <summary>A wider trail is regraded this far to both sides of its middle only. The rest of it keeps its ground: on a trail of 300 m it
        /// would be earth for nothing, because the rating reads the middle.</summary>
        public const float MaxHalfM = 30f;
        /// <summary>Beyond the trail's edge a change runs out by 1 m per this many meters, on top of the ground's own slope.</summary>
        public const float SideRunM = 2f;
        /// <summary>The farthest a change reaches beyond the trail's edge.</summary>
        public const float SideM = MaxDepthM * SideRunM;
        /// <summary>The rolls beside the middle are evened out over this length along the trail, where the trail is regraded.</summary>
        private const float EvenM = 40f;
        private const float BankM = 0.7f;         // the steepest change beside the trail, m per m
        private const float EndRise = 0.3f;       // the same from an end on: no hump at a joined trail or a station
        private const float JumpCells = 4f;
        private const float PadM = 4f;            // the changed cells and one more round them
        private const float FadeM = 20f;
        private const int Lanes = 17;             // odd: the middle one is the center line
        private const float FromM = 0.02f;        // a change this small is none

        /// <summary>The rating to offer for a trail that rates <paramref name="band"/>: the player's target, or the next easier one without
        /// a target (Flat). Flat = no offer: it is no harder than the target, or nothing is easier.</summary>
        public static SlopeBand TargetOf(SlopeBand band, SlopeBand target)
        {
            if (band <= SlopeBand.Green || band > SlopeBand.DoubleBlack)
                return SlopeBand.Flat;
            if (target <= SlopeBand.Flat || target > SlopeBand.Black)
                return (SlopeBand)((int)band - 1);
            return band > target ? target : SlopeBand.Flat;
        }

        /// <summary>The rect of the heightmap a regrade of <paramref name="shape"/> can touch. False off the map.</summary>
        public static bool Bounds(GradeMap map, TrailShape shape, out int4 rect)
        {
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            for (int k = 0; k < shape.Count; k++)
            {
                float r = 0.5f * shape.Width[k] + SideM + PadM;
                lo = math.min(lo, shape.Pos[k] - r);
                hi = math.max(hi, shape.Pos[k] + r);
            }
            return Rect(map, lo, hi, out rect);
        }

        private static bool Rect(GradeMap map, float2 lo, float2 hi, out int4 rect)
        {
            int2 a = math.max((int2)math.floor(map.ToTexel(lo)), 0), b = math.min((int2)math.ceil(map.ToTexel(hi)), map.Res - 1);
            rect = new int4(a, b - a + 1);
            return math.all(b >= a);
        }

        /// <summary>The whole regrade. The line first stays for some meters at both ends. If that finds nothing, only the cells round the ends stay
        /// (Ground): a trail that starts steep needs those meters.</summary>
        public static RegradeResult Solve(RegradeInput inp)
        {
            var sw = Stopwatch.StartNew();
            var held = new List<float2[]>(inp.Held);
            RegradeResult res;
            for (int round = 0; ; round++)
            {
                res = Eased(inp, held, true);
                if (!res.Canceled && (res.Refusal == RegradeRefusal.TooDeep || res.Refusal == RegradeRefusal.TooClose || res.Refusal == RegradeRefusal.StillHard))
                {
                    RegradeResult free = Eased(inp, held, false);
                    if (free.Canceled || free.Ok || (free.Refusal == RegradeRefusal.TooDeep && res.Refusal == RegradeRefusal.TooDeep && free.DepthM < res.DepthM))
                        res = free;
                }
                if (!res.Ok || !HoldRerated(inp, res, held, round >= MaxRounds))
                    break;
            }
            res.TotalMs = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        /// <summary>One solve. When the finished ground misses the rating (its cells round a tight bend), it is tried twice more, a little gentler.</summary>
        private static RegradeResult Eased(RegradeInput inp, List<float2[]> held, bool endsStay)
        {
            float ease = 1f;
            RegradeResult res = Try(inp, held, ease, endsStay);
            for (int k = 0; k < 2 && !res.Canceled && res.Refusal == RegradeRefusal.StillHard; k++)
                res = Try(inp, held, ease -= 0.05f, endsStay);
            return res;
        }

        private const int MaxRounds = 2;
        private const sbyte Unrated = -3;         // GradeSolver.RateCrossed: the rating did not finish

        /// <summary>The other runs (trails and bowls) the new ground gives another rating, or whose rating did not finish, go into <paramref name="held"/>: the next round leaves their ground alone.
        /// <paramref name="all"/>: every run it touches. False when there is none.</summary>
        private static bool HoldRerated(RegradeInput inp, RegradeResult res, List<float2[]> held, bool all)
        {
            List<float2[]> runs = inp.Obstacles.Runs;
            var touched = new bool[runs.Count];
            bool any = false, more = false;
            for (int k = 0; k < touched.Length; k++)
            {
                if (held.Contains(runs[k]) || !Touches(inp.Map, res.Raster, runs[k]))
                    continue;
                if (all || (inp.Covers != null && !inp.Covers(runs[k])))
                {
                    held.Add(runs[k]);
                    more = true;
                }
                else
                    touched[k] = any = true;
            }
            if (!any)
                return more;
            var rate = new GradeSolveInput { Map = inp.Map, Obstacles = inp.Obstacles, Height = inp.Height, RateOrigin = inp.RateOrigin, RateTexel = inp.RateTexel };
            sbyte[] before = GradeSolver.RateCrossed(rate, res.Raster, touched, false), after = GradeSolver.RateCrossed(rate, res.Raster, touched, true);
            for (int k = 0; k < touched.Length; k++)
            {
                if (touched[k] && (before[k] != after[k] || before[k] == Unrated))
                {
                    held.Add(runs[k]);
                    more = true;
                }
            }
            return more;
        }

        /// <summary>The solved ground still leaves the lots and the held outlines of today alone: something may have been built since the solve.
        /// False: <paramref name="at"/> = the first changed cell that is too near, <paramref name="run"/> = to an outline, not to a lot.</summary>
        public static bool StillFree(GradeMap map, GradeRaster r, List<GradeObstacles.Lot> lots, IList<float2[]> held, out float2 at, out bool run)
        {
            var limits = new RegradeLimits(map, lots, held);
            for (int t = 0; t < r.Zone.Length; t++)
            {
                if (r.Zone[t] == 0)
                    continue;
                at = map.TexelCenter(r.X0 + t % r.W, r.Z0 + t / r.W);
                float change = math.abs(r.After[t] - r.Before[t]);
                if (change > limits.At(at, change, out run) + map.StepM)   // the solve rounded to the map's steps
                    return false;
            }
            at = default;
            run = false;
            return true;
        }

        /// <summary>A rectangle of cells the regrade digs or fills by more than a little, for the preview.</summary>
        public struct Patch
        {
            public int2 From, To;                 // the first and the last cell
            public bool Cut;
        }

        /// <summary>Every cell that moves by more than <paramref name="fromM"/>, as rectangles: the runs along x, and rows with the same run as one.</summary>
        public static List<Patch> Patches(GradeRaster r, float fromM)
        {
            var into = new List<Patch>();
            var open = new Dictionary<int3, int>();   // the runs of the row before: from, to, cut -> its patch
            var next = new Dictionary<int3, int>();
            int Sign(int i, int j)
            {
                int t = j * r.W + i;
                float change = r.Zone[t] == 0 ? 0f : r.After[t] - r.Before[t];
                return change < -fromM ? -1 : change > fromM ? 1 : 0;
            }
            for (int j = 0; j < r.H; j++)
            {
                next.Clear();
                for (int i = 0; i < r.W; i++)
                {
                    int sign = Sign(i, j), from = i;
                    if (sign == 0)
                        continue;
                    while (i + 1 < r.W && Sign(i + 1, j) == sign)
                        i++;
                    var key = new int3(from, i, sign);
                    if (open.TryGetValue(key, out int k))
                    {
                        Patch p = into[k];
                        p.To.y = r.Z0 + j;
                        into[k] = p;
                    }
                    else
                    {
                        k = into.Count;
                        into.Add(new Patch { From = new int2(r.X0 + from, r.Z0 + j), To = new int2(r.X0 + i, r.Z0 + j), Cut = sign < 0 });
                    }
                    next[key] = k;
                }
                (open, next) = (next, open);
            }
            return into;
        }

        private static bool Touches(GradeMap map, GradeRaster r, float2[] ring)
        {
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            foreach (float2 p in ring)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            if (!Rect(map, lo, hi, out int4 box))
                return false;
            int i0 = math.max(box.x, r.X0), i1 = math.min(box.x + box.z, r.X0 + r.W), j0 = math.max(box.y, r.Z0), j1 = math.min(box.y + box.w, r.Z0 + r.H);
            for (int j = j0; j < j1; j++)
                for (int i = i0; i < i1; i++)
                    if (r.Zone[r.Index(i, j)] != 0 && RingMath.Inside(ring, map.TexelCenter(i, j)))
                        return true;
            return false;
        }

        private static RegradeResult Try(RegradeInput inp, List<float2[]> held, float ease, bool endsStay)
        {
            var res = new RegradeResult { Band = SlopeBand.DoubleBlack };
            var sw = Stopwatch.StartNew();
            SpineLine spine = TrailRules.SpineOf(inp.Shape.Pos);
            if (spine == null || !RegradeLimit.Of(inp.Target, out RegradeLimit limit))
                return Refused(res, RegradeRefusal.NotHarder);
            int n = spine.At.Length;
            var g = new float[n];
            var room = new float[n];
            var byRun = new bool[n];
            var limits = new RegradeLimits(inp.Map, inp.Obstacles.Lots, held);
            for (int k = 0; k < n; k++)
            {
                g[k] = inp.Height(new float3(spine.At[k].x, 0f, spine.At[k].y));
                if (!SkiMath.IsFinite(g[k]))
                {
                    res.Guard = GradeGuardKind.OffMap;
                    res.At = spine.At[k];
                    return Refused(res, RegradeRefusal.Guard);
                }
                room[k] = limits.At(spine.At[k], MaxDepthM, out byRun[k]);
            }
            res.Spine = spine;
            res.Ground = g;
            res.Half = HalfWidths(inp.Shape, spine);
            // the ground at an end is read from the cells round it: none of them may move
            float endM = !endsStay ? 0f : math.length(inp.Map.Cell) + spine.D[n - 1] / (n - 1);
            RegradeLine line = RegradeLine.Solve(g, spine.D, limit, MaxDepthM, room, byRun, ease, endM);
            res.Y = line.Y;
            res.DepthM = line.DepthM;
            res.LineMs = sw.Elapsed.TotalMilliseconds;
            if (line.Refusal != RegradeRefusal.None)
            {
                if (line.Refusal == RegradeRefusal.TooDeep)
                    res.DepthM = math.max(line.DepthM, RegradeLine.NeedM(g, spine.D, limit, endM));   // all it would need
                if (line.At >= 0)
                    res.At = spine.At[line.At];
                return Refused(res, line.Refusal);
            }
            for (int k = 0; k + 1 < n; k++)
                if (math.max(math.abs(line.Y[k] - g[k]), math.abs(line.Y[k + 1] - g[k + 1])) > FromM)
                    res.LengthM += spine.D[k + 1] - spine.D[k];
            if (res.LengthM <= 0f)
                return Refused(res, RegradeRefusal.NotHarder);
            if (inp.Cancel != null && inp.Cancel.Requested)
                return Canceled(res);

            res.Raster = Ground(inp, spine, g, line.Y, res.Half, limits, out bool unknown, out float2 where);
            res.GroundMs = sw.Elapsed.TotalMilliseconds - res.LineMs;
            if (unknown)
            {
                res.Guard = GradeGuardKind.OffMap;
                res.At = where;
                return Refused(res, RegradeRefusal.Guard);
            }
            if (res.Raster == null)
                return Refused(res, RegradeRefusal.TooLarge);
            GradeRaster r = res.Raster;
            res.DepthM = math.max(r.MaxCutM, r.MaxFillM);
            if (inp.Cancel != null && inp.Cancel.Requested)
                return Canceled(res);
            inp.Obstacles.WetTexels.Clear();
            for (int t = 0; inp.IsWet != null && t < r.Zone.Length; t++)
                if (r.Zone[t] != 0 && inp.IsWet(r.X0 + t % r.W, r.Z0 + t / r.W))
                    inp.Obstacles.WetTexels.Add(new int2(r.X0 + t % r.W, r.Z0 + t / r.W));
            res.Guard = GradeGuards.Check(inp.Map, r, inp.Obstacles, out res.At);
            if (res.Guard != GradeGuardKind.None)
                return Refused(res, RegradeRefusal.Guard);

            Rate(inp, res);
            res.RateMs = sw.Elapsed.TotalMilliseconds - res.LineMs - res.GroundMs;
            return res.Band > inp.Target ? Refused(res, RegradeLine.NoAnswer(g, spine.D, limit)) : res;
        }

        private static RegradeResult Refused(RegradeResult res, RegradeRefusal why)
        {
            res.Refusal = why;
            return res;
        }

        private static RegradeResult Canceled(RegradeResult res)
        {
            res.Canceled = true;
            return res;
        }

        /// <summary>Rates the trail on the new ground as the game does: its outline ring, then its center line.</summary>
        private static void Rate(RegradeInput inp, RegradeResult res)
        {
            var ground = new GradeRaster.Sampler { Map = inp.Map, R = res.Raster, After = true, Outside = inp.Height };
            Func<float2, float> at = xz => ground.Sample(new float3(xz.x, 0f, xz.y));
            TrailProfile prof = TrailRules.Profile(inp.Shape, at);
            res.Band = prof.Band;
            res.S = prof.DropGrade;
            res.P = prof.MaxGrade;
            if (inp.Ring == null || inp.Ring.Length < 3 || !(inp.RateTexel > 0f))
                return;
            var nodes = new float3[inp.Ring.Length];
            for (int k = 0; k < nodes.Length; k++)
                nodes[k] = new float3(inp.Ring[k].x, at(inp.Ring[k]), inp.Ring[k].y);
            var rated = new SlopeResult();
            if (SkiRunRater.Rate(nodes, nodes.Length, inp.RateOrigin, ref ground, inp.RateTexel, 0, new SlopeGrid(), null, rated, out int _, out float _,
                                 out float _) != RateStatus.Rated)
                return;
            SkiSlopeClassifier.AddSpine(rated, res.Spine, at);
            res.Band = (SlopeBand)math.max((int)res.Band, (int)rated.Band);   // the live estimate must agree
            res.S = rated.DropGrade;
            res.P = rated.RatingGrade;
        }

        // ---- the ground

        /// <summary>The nearest place of the center line to a texel.</summary>
        private struct Near
        {
            public float D2, S;                   // squared distance; the place in points (2.5 = half way between points 2 and 3)
            public float Side;                    // the distance to the left (positive) or to the right
        }

        /// <summary>The new ground, one height per cell of the heightmap in its own steps. The middle follows <paramref name="y"/>. Across the
        /// width every place moves by as much as the middle, so the side slope stays, and the rolls beside the middle are evened out. Beyond the
        /// edges the change runs out over SideRunM. Between two legs of a zigzag the ground takes a share of both. The cells round both ends stay,
        /// from there on a change grows by EndRise.
        /// Null: too large, or with <paramref name="unknown"/> a height at <paramref name="where"/> is no number.</summary>
        private static GradeRaster Ground(RegradeInput inp, SpineLine spine, float[] g, float[] y, float[] half, RegradeLimits limits, out bool unknown, out float2 where)
        {
            GradeMap map = inp.Map;
            int n = y.Length;
            float[] move = Moves(inp, spine, g, y, half, out unknown, out where);
            if (unknown)
                return null;
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            for (int k = 0; k < n; k++)
            {
                float most = 0f;
                for (int l = 0; l < Lanes; l++)
                    most = math.max(most, math.abs(move[k * Lanes + l]));
                if (most <= FromM)
                    continue;
                lo = math.min(lo, spine.At[k] - half[k] - most * SideRunM - PadM);
                hi = math.max(hi, spine.At[k] + half[k] + most * SideRunM + PadM);
            }
            if (!Rect(map, lo, hi, out int4 rect) || GradeRaster.TooLarge(rect))
                return null;
            int count = rect.z * rect.w;
            var r = new GradeRaster
            {
                X0 = rect.x, Z0 = rect.y, W = rect.z, H = rect.w, TexelAreaM2 = map.Cell.x * map.Cell.y,
                Before = new float[count], After = new float[count], Zone = new byte[count],
                LotHeld = new bool[count],        // the lots are in RegradeLimits: GradeGuards.Check must not test them again
            };
            Near[] first = new Near[count], other = new Near[count];
            for (int t = 0; t < count; t++)
                first[t].D2 = other[t].D2 = float.PositiveInfinity;
            Nearest(map, r, spine, half, first, null);
            Nearest(map, r, spine, half, other, first);

            var moves = new float[count];
            var tops = new bool[count];
            for (int t = 0; t < count; t++)
            {
                if (!(first[t].D2 < float.PositiveInfinity))
                    continue;
                moves[t] = MoveAt(first[t], half, move, out tops[t]);
                if (other[t].D2 < float.PositiveInfinity)
                {
                    float a = 1f / (first[t].D2 + 0.01f), b = 1f / (other[t].D2 + 0.01f);
                    moves[t] = (a * moves[t] + b * MoveAt(other[t], half, move, out bool _)) / (a + b);
                }
            }
            RunOut(moves, tops, first, half, spine.D[n - 1] / (n - 1), r.W, r.H, map.Cell);

            for (int t = 0; t < count; t++)
            {
                float2 c = map.TexelCenter(r.X0 + t % r.W, r.Z0 + t / r.W);
                float before = inp.Height(new float3(c.x, 0f, c.y)), m = moves[t];
                r.Before[t] = r.After[t] = before;
                if (math.abs(m) <= FromM)
                    continue;
                if (!SkiMath.IsFinite(before))
                {
                    unknown = true;
                    where = c;
                    return null;
                }
                float end = math.sqrt(math.min(math.distancesq(c, spine.At[0]), math.distancesq(c, spine.At[n - 1])));
                float room = math.min(limits.At(c, math.abs(m), out bool _), EndRise * math.max(0f, end - math.length(map.Cell)));
                float after = map.ToHeight(map.ToU16(before + math.clamp(m, -room, room))), change = after - before;
                if (math.abs(change) < 0.75f * map.StepM)
                    continue;
                r.After[t] = after;
                r.Zone[t] = (byte)(tops[t] ? 2 : 1);
                r.Changed++;
                if (change < 0f)
                {
                    r.CutM3 -= change * r.TexelAreaM2;
                    r.MaxCutM = math.max(r.MaxCutM, -change);
                }
                else
                {
                    r.FillM3 += change * r.TexelAreaM2;
                    r.MaxFillM = math.max(r.MaxFillM, change);
                }
            }
            return r;
        }

        /// <summary>Beside the trail no change ends in a wall: the ground follows a neighbor's cut or fill less BankM per meter. On the trail
        /// it does so only near the edge inside a bend, where the nearest place of the line jumps from one side of the bend to the other.</summary>
        private static void RunOut(float[] moves, bool[] tops, Near[] near, float[] half, float stepM, int w, int h, float2 cell)
        {
            float dx = BankM * cell.x, dz = BankM * cell.y, jump = JumpCells * math.cmax(cell) / stepM;
            bool Takes(int t, int from) => !tops[t] ||
                (math.abs(near[t].S - near[from].S) > jump && math.abs(near[t].Side) > 0.5f * half[math.min((int)near[t].S, half.Length - 1)]);
            for (int pass = 0; pass < 2; pass++)
            {
                int s = pass == 0 ? 1 : -1;
                for (int q = 0; q < moves.Length; q++)
                {
                    int t = pass == 0 ? q : moves.Length - 1 - q, i = t % w, j = t / w;
                    if (i - s >= 0 && i - s < w && Takes(t, t - s))
                        moves[t] = Follow(moves[t], moves[t - s], dx);
                    if (j - s >= 0 && j - s < h && Takes(t, t - s * w))
                        moves[t] = Follow(moves[t], moves[t - s * w], dz);
                }
            }
        }

        private static float Follow(float m, float beside, float less)
        {
            float most = math.abs(beside) - less;
            return most > 0f && (beside > 0f ? m < most : m > -most) ? math.sign(beside) * most : m;
        }

        /// <summary>Half the width that moves with the middle, at each point of the line.</summary>
        private static float[] HalfWidths(TrailShape shape, SpineLine spine)
        {
            float[] arc = TrailRules.Arc(shape.Pos);
            var half = new float[spine.D.Length];
            for (int k = 0; k < half.Length; k++)
            {
                int s = TrailRules.SegmentAt(arc, spine.D[k]);
                float run = arc[s + 1] - arc[s];
                half[k] = math.min(MaxHalfM, 0.5f * math.lerp(shape.Width[s], shape.Width[s + 1], run > 1e-6f ? math.saturate((spine.D[k] - arc[s]) / run) : 0f));
            }
            return half;
        }

        /// <summary>How far the ground moves at each point of the line and each lane across it: the middle's own move, plus what evens out the
        /// rolls of that lane (its height over the middle, averaged along the trail). <paramref name="unknown"/>: a height within the width is no number.</summary>
        private static float[] Moves(RegradeInput inp, SpineLine spine, float[] g, float[] y, float[] half, out bool unknown, out float2 where)
        {
            unknown = false;
            where = default;
            int n = g.Length;
            float stepM = spine.D[n - 1] / (n - 1);
            int fade = math.max(1, (int)math.round(FadeM / stepM)), even = math.max(1, (int)math.round(0.5f * EvenM / stepM));
            float[] share = RegradeLine.Shares(y, g, 10f * FromM, fade);
            var move = new float[n * Lanes];
            var over = new float[n];
            var sum = new float[n + 1];
            for (int l = 0; l < Lanes; l++)
            {
                float u = 2f * l / (Lanes - 1) - 1f;
                bool middle = 2 * l == Lanes - 1;
                for (int k = 0; k < n && !middle; k++)
                {
                    float2 t = math.normalizesafe(spine.At[math.min(k + 1, n - 1)] - spine.At[math.max(k - 1, 0)], new float2(1f, 0f));
                    float2 p = spine.At[k] + u * half[k] * new float2(-t.y, t.x);
                    over[k] = inp.Height(new float3(p.x, 0f, p.y)) - g[k];
                    if (!SkiMath.IsFinite(over[k]))
                    {
                        unknown = true;
                        where = p;
                        return null;
                    }
                    sum[k + 1] = sum[k] + over[k];
                }
                for (int k = 0; k < n; k++)
                {
                    float m = y[k] - g[k];
                    if (!middle && share[k] > 0f)
                    {
                        int a = math.max(0, k - even), b = math.min(n - 1, k + even);
                        m += share[k] * ((sum[b + 1] - sum[a]) / (b - a + 1) - over[k]);
                    }
                    move[k * Lanes + l] = math.clamp(m, -MaxDepthM, MaxDepthM);
                }
            }
            return move;
        }

        /// <summary>For every cell the nearest place of the line within the trail's width and SideM. With <paramref name="not"/>: the nearest
        /// place on another leg, more trail away from that one than a bend needs.</summary>
        private static void Nearest(GradeMap map, GradeRaster r, SpineLine spine, float[] half, Near[] into, Near[] not)
        {
            int n = spine.At.Length;
            float stepM = spine.D[n - 1] / (n - 1);
            for (int k = 0; k + 1 < n; k++)
            {
                float2 a = spine.At[k], b = spine.At[k + 1];
                float reach = math.max(half[k], half[k + 1]) + SideM;
                int2 lo = math.max((int2)math.ceil(map.ToTexel(math.min(a, b) - reach)), new int2(r.X0, r.Z0));
                int2 hi = math.min((int2)math.floor(map.ToTexel(math.max(a, b) + reach)), new int2(r.X0 + r.W - 1, r.Z0 + r.H - 1));
                float2 ab = b - a;
                float len2 = math.max(1e-6f, math.lengthsq(ab)), apart = (4f * half[k] + 2f * SideM) / stepM;
                for (int j = lo.y; j <= hi.y; j++)
                {
                    for (int i = lo.x; i <= hi.x; i++)
                    {
                        float2 v = map.TexelCenter(i, j) - a;
                        float u = math.saturate(math.dot(v, ab) / len2), d2 = math.lengthsq(v - u * ab);
                        int t = (j - r.Z0) * r.W + (i - r.X0);
                        if (d2 >= into[t].D2 || d2 > reach * reach || (not != null && math.abs(not[t].S - (k + u)) < apart))
                            continue;
                        into[t] = new Near { D2 = d2, S = k + u, Side = ab.x * v.y - ab.y * v.x >= 0f ? math.sqrt(d2) : -math.sqrt(d2) };
                    }
                }
            }
        }

        /// <summary>The move of a cell, from its nearest place. <paramref name="top"/>: within the trail's width.</summary>
        private static float MoveAt(in Near at, float[] half, float[] move, out bool top)
        {
            int n = half.Length, k = math.min((int)at.S, n - 2);
            float f = at.S - k, h = math.lerp(half[k], half[k + 1], f), past = math.abs(at.Side) - h;
            top = past <= 0f;
            float lane = (math.clamp(at.Side / math.max(h, 0.1f), -1f, 1f) + 1f) * 0.5f * (Lanes - 1);
            int l = math.min((int)lane, Lanes - 2), row = k * Lanes + l;
            float e = lane - l;
            float m = math.lerp(math.lerp(move[row], move[row + 1], e), math.lerp(move[row + Lanes], move[row + Lanes + 1], e), f);
            return top ? m : math.sign(m) * math.max(0f, math.abs(m) - past / SideRunM);
        }
    }
}
