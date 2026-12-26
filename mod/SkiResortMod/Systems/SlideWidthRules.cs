// How wide a slide's snow lies to each side at every place of its path, and the fingers of its end. One shape for the drawn slide
// (AvalancheLookRules) and for what a slide of the map hits (AvalancheAreaRules), so nothing is hit beside the snow. Pure.
//   Sides   by part of the path (start, track, deposit), the ground beside it (narrow in a gully, wide on open ground) and uneven noise.
//   Toe     two to four fingers with notches between them.
// Made once per slide and only from its saved row (release, length, half width) and the ground. EngineNotes/SlideWidthRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One cross line of a slide's snow in the plan: from its left edge through the path to its right edge.</summary>
    internal struct SlideRow
    {
        public float3 Mid;            // on the path, at the ground's height
        public float2 Left, Right;
        public float AtM;             // m down the path
    }

    /// <summary>A slide's rows (a list in the test host, native memory in the job).</summary>
    internal interface ISlideRows
    {
        SlideRow this[int i] { get; }
    }

    /// <summary>The end of a slide: how far each place across it stops short of the slide's length.</summary>
    internal struct SlideToe
    {
        public float LeftM, RightM;   // the snow's half widths at the end
        public float DepthM;          // the scale of the fingers' lengths (m)
        public uint Seed;

        /// <summary>No place of the end lies farther back than this.</summary>
        public float DeepestM => DepthM * SlideWidthRules.NotchMost;

        /// <summary>How far (m) the snow ends above the slide's lowest point at <paramref name="offM"/> beside the path (left is negative).
        /// Fingers of unequal width lie side by side; each has its own blunt tip, and each gap between two its own depth.</summary>
        public float BackM(float offM)
        {
            float x = math.clamp(offM / math.max(1f, offM < 0f ? LeftM : RightM), -1f, 1f), widest = math.max(LeftM, RightM), sum = 0f;
            int n = 2 + (widest >= SlideWidthRules.ThreeFingersM && Hash(1u, 0u) < 0.6f ? 1 : 0) + (widest >= SlideWidthRules.FourFingersM && Hash(1u, 1u) < 0.4f ? 1 : 0);
            int lead = (int)((n - 0.001f) * Hash(2u, 0u));
            for (int i = 0; i < n; i++)
                sum += Wide(i);
            float from = -1f, to = 1f;
            int at = 0;
            for (; at < n; at++)
            {
                to = at == n - 1 ? 1f : from + 2f * Wide(at) / sum;
                if (x <= to || at == n - 1)
                    break;
                from = to;
            }
            float u = (2f * x - from - to) / math.max(1e-3f, to - from), v = math.saturate(math.abs(u));
            int gap = u < 0f ? at : at + 1;   // 0 and n: the end's own corners
            float tip = Tip(at, lead), deep = gap == 0 || gap == n ? math.lerp(0.5f, 0.95f, Hash(6u, (uint)gap)) :
                math.max(math.max(Tip(gap - 1, lead), Tip(gap, lead)) + 0.1f, math.lerp(0.35f, 1.1f, Hash(6u, (uint)gap)));
            float back = math.lerp(tip, deep, math.lerp(v * v * v * v, v * v * (3f - 2f * v), 0.25f));
            return DepthM * math.clamp(back + 0.05f * (1f + SlideWidthRules.Uneven(offM, 0.16f * (LeftM + RightM), Seed)), 0f, SlideWidthRules.NotchMost);
        }

        private float Wide(int i) => math.lerp(0.6f, 1.7f, Hash(4u, (uint)i));

        private float Tip(int i, int lead) => i == lead ? 0f : math.lerp(0.1f, 0.75f, Hash(5u, (uint)i));

        private float Hash(uint a, uint b) => TrailRibbonRules.Hash01(a, 0xF16u + b, Seed);
    }

    internal static class SlideWidthRules
    {
        public const float StepM = 2f;                // the sides are kept at this step along the drawing frame, straight between
        // the snow's half width as shares of the slide's half width (HalfM, which no side ever passes)
        public const float CrownShare = 0.94f, StartShare = 0.76f, TrackShare = 0.62f, DepositShare = 0.9f, EndShare = 0.72f, LeastShare = 0.2f;
        public const float LeastM = 4f;
        // the ground beside the path: its grade away from the path, uphill narrows and downhill widens
        public const float GullyGrade = 0.24f, OpenGrade = 0.20f, GullyFactor = 0.5f, OpenFactor = 1.32f, GroundSmoothM = 18f;
        public const float BendShare = 0.28f;         // the outer side of a bend gets up to this much more
        // the uneven edge: long steps, bulges and small bites, each with its own length. A slide 60 m wide has these, a smaller one shorter ones
        public const float StepWaveM = 120f, BulgeWaveM = 46f, BiteWaveM = 15f, RoughWaveM = 150f, SwingWaveM = 240f, WaveHalfM = 30f;
        public const float StepAmp = 0.24f, BulgeAmp = 0.22f, BiteAmp = 0.16f, SwingShare = 0.13f;
        public const float SlopeMax = 0.8f;           // a side moves at most this much per meter down the path
        public const float ThreeFingersM = 14f, FourFingersM = 34f, NotchMost = 1.2f, FingerShare = 0.26f, FingerHalves = 1.2f;

        /// <summary>The seed of a slide's outline: its release point as it is saved.</summary>
        public static uint SeedOf(float2 release) => HazardSlideRules.Fmix32(math.hash((int2)math.round(release * 100f)));

        /// <summary>The deposit's length (m) on a slide that runs <paramref name="spanM"/> below its start zone.</summary>
        public static float DepositM(float spanM)
        {
            float d = math.max(AvalancheLookRules.DepositMinM, AvalancheLookRules.DepositShare * spanM), over = d - AvalancheLookRules.DepositMaxM;
            if (over > 0f)
                d = AvalancheLookRules.DepositMaxM + AvalancheLookRules.DepositLongShare / AvalancheLookRules.DepositShare * over;
            return math.min(d, AvalancheLookRules.DepositSpanShare * spanM);
        }

        /// <summary>The fingers of a slide <paramref name="lengthM"/> long whose snow ends <paramref name="leftM"/> and <paramref name="rightM"/> wide.</summary>
        private static SlideToe Toe(float lengthM, float leftM, float rightM, uint seed)
        {
            float deposit = DepositM(math.max(0f, lengthM - SlidePathRules.ZoneOf(lengthM)));
            return new SlideToe { LeftM = leftM, RightM = rightM, DepthM = math.min(FingerShare * deposit, 0.5f * FingerHalves * (leftM + rightM)), Seed = seed ^ 0xF1A6E5u };
        }

        /// <summary>The drawn slide's end, from its sides.</summary>
        public static SlideToe Toe(float2[] sides, float lengthM, uint seed) =>
            Toe(lengthM, At(sides, SlidePathRules.AboveM + lengthM, 0), At(sides, SlidePathRules.AboveM + lengthM, 1), seed);

        /// <summary>The same end, from the slide's rows.</summary>
        public static SlideToe Toe<R>(ref R rows, in AvalancheZone z) where R : struct, ISlideRows
        {
            if (z.RowCount == 0)
                return default;
            SlideRow last = rows[z.RowFrom + z.RowCount - 1];
            return Toe(last.AtM, math.distance(last.Mid.xz, last.Left), math.distance(last.Mid.xz, last.Right), SeedOf(z.Release));
        }

        /// <summary>Uneven values from -1 to 1 along a line: they change at places set by the seed, 0.2 to 1.8 x <paramref name="waveM"/> apart, so
        /// no distance repeats. <paramref name="sharp"/> 1 = a soft change from place to place, more = a step between them.</summary>
        public static float Uneven(float atM, float waveM, uint seed, float sharp = 1f)
        {
            float x = atM / waveM;
            int i = (int)math.floor(x);
            if (x < Place(i, seed))
                i--;
            float a = Place(i, seed), t = math.saturate(((x - a) / (Place(i + 1, seed) - a) - 0.5f) * sharp + 0.5f);
            return 2f * math.lerp(TrailRibbonRules.Hash01((uint)i, 0x7Eu, seed), TrailRibbonRules.Hash01((uint)(i + 1), 0x7Eu, seed), t * t * (3f - 2f * t)) - 1f;
        }

        private static float Place(int i, uint seed) => i + 0.1f + 0.8f * TrailRibbonRules.Hash01((uint)i, 0x91u, seed);

        /// <summary>The uneven part of one side's width, about -0.45 to 0.45. <paramref name="scale"/>: the slide's size (Scale). Long stretches
        /// are smooth, others are rough.</summary>
        public static float Ragged(float atM, float scale, uint seed)
        {
            float rough = math.saturate(0.5f + 0.75f * Uneven(atM, RoughWaveM * scale, seed ^ 0x4A11u));
            return StepAmp * Uneven(atM, StepWaveM * scale, seed ^ 0x4A12u, 2.6f) + BulgeAmp * (0.35f + 0.9f * rough) * Uneven(atM, BulgeWaveM * scale, seed ^ 0x4A13u) +
                   BiteAmp * (0.15f + 1.35f * rough) * Uneven(atM, BiteWaveM * scale, seed ^ 0x4A14u, 1.4f);
        }

        public static float Scale(float halfM) => math.clamp(halfM / WaveHalfM, 0.45f, 1.15f);

        public static uint SideSeed(uint seed, int side) => seed ^ (side == 0 ? 0x7AC1u : 0x7AC2u);

        /// <summary>The two sides' half widths (m, x = left) every StepM along the drawing frame of <paramref name="path"/> (SlidePathRules.Frame).
        /// None is over <paramref name="halfM"/>.</summary>
        public static float2[] Sides(Func<float2, float> h, float2[] path, float halfM, uint seed)
        {
            var f = new SpineFrame(SlidePathRules.Frame(path, halfM));
            int n = (int)math.ceil(f.LengthM / StepM) + 1;
            float len = SlidePathRules.Length(path), zone = SlidePathRules.ZoneOf(len), deposit = DepositM(len - zone), head = len - deposit;
            float fan = math.clamp(0.35f * (head - zone), 6f, 60f), reach = math.max(12f, halfM), scale = Scale(halfM);
            var ground = new float2[n];
            var most = new float2[n];
            for (int i = 0; i < n; i++)
            {
                float at = i * StepM;
                float2 t = f.Tangent(at), p = f.Point(at, 0f), right = new float2(t.y, -t.x);
                float y = h(p);
                ground[i] = new float2(OfGround(h, p, y, -right, reach), OfGround(h, p, y, right, reach));
                // the bend: over +-12 m, so a short kink does not count
                float2 a = f.Tangent(at - 12f), b = f.Tangent(at + 12f);
                float turn = math.asin(math.clamp(a.x * b.y - a.y * b.x, -1f, 1f)) / 24f;   // over 0: to the left
                float outer = math.min(BendShare, 0.7f * math.abs(turn) * halfM), inner = 0.85f / math.max(1e-4f, math.abs(turn));
                ground[i] *= turn > 0f ? new float2(1f, 1f + outer) : new float2(1f + outer, 1f);
                most[i] = turn > 0f ? new float2(inner, halfM) : new float2(halfM, inner);   // the rows never cross inside a tight bend
            }
            var sides = new float2[n];
            int k = (int)math.round(GroundSmoothM / StepM);
            for (int i = 0; i < n; i++)
            {
                float2 g = 0f;
                float w = 0f;
                for (int j = math.max(0, i - k); j <= math.min(n - 1, i + k); j++)
                {
                    float c = 1f + math.cos(math.PI * (j - i) / (k + 1));
                    g += c * ground[j];
                    w += c;
                }
                g /= w;
                float at = math.clamp(i * StepM - SlidePathRules.AboveM, 0f, len);
                float toTrack = Smooth((at - 0.75f * zone) / math.max(8f, 0.6f * zone)), toDeposit = Smooth((at - (head - fan)) / (1.6f * fan)), own = toTrack * (1f - toDeposit);
                float share = math.lerp(math.lerp(math.lerp(CrownShare, StartShare, math.saturate(at / zone)), TrackShare, toTrack),
                    math.lerp(DepositShare, EndShare, Smooth((at - head) / deposit * 1.4f - 0.4f)), toDeposit);   // a tongue: widest above its middle
                float even = Smooth(at / (0.5f * zone));   // the slab breaks clean: no bites right below the crown
                float swing = SwingShare * (0.3f + 0.7f * own) * Uneven(at, SwingWaveM * scale, seed ^ 0x5319u);
                for (int s = 0; s < 2; s++)
                {
                    float x = share * math.lerp(1f, g[s], 0.45f + 0.55f * own) * (1f + even * (0.8f + 0.2f * own) * Ragged(at, scale, SideSeed(seed, s))) + (s == 0 ? swing : -swing);
                    x = x < 0.75f ? x : 0.75f + 0.25f * (1f - math.exp(-(x - 0.75f) / 0.25f));   // toward the most, never a straight line along it
                    sides[i][s] = math.min(halfM * math.max(LeastShare, x), most[i][s]);
                }
                sides[i] = math.clamp(sides[i], math.min(LeastM, halfM), halfM);
            }
            for (int i = 1; i < n; i++)
                sides[i] = math.min(sides[i], sides[i - 1] + SlopeMax * StepM);
            for (int i = n - 2; i >= 0; i--)
                sides[i] = math.min(sides[i], sides[i + 1] + SlopeMax * StepM);
            var soft = new float2[n];
            for (int i = 0; i < n; i++)
                soft[i] = 0.25f * sides[math.max(0, i - 1)] + 0.5f * sides[i] + 0.25f * sides[math.min(n - 1, i + 1)];
            return soft;
        }

        /// <summary>The ground's factor on one side: GullyFactor where it rises away from the path, OpenFactor where it falls away.</summary>
        private static float OfGround(Func<float2, float> h, float2 p, float y, float2 way, float reachM)
        {
            float rise = 0.5f * ((h(p + 0.6f * reachM * way) - y) / (0.6f * reachM) + (h(p + 1.2f * reachM * way) - y) / (1.2f * reachM));
            if (!math.isfinite(rise))
                return 1f;
            return rise > 0f ? math.lerp(1f, GullyFactor, math.saturate(rise / GullyGrade)) : math.lerp(1f, OpenFactor, math.saturate(-rise / OpenGrade));
        }

        private static float Smooth(float t)
        {
            t = math.saturate(t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>The half width (m) of <paramref name="side"/> (0 left, 1 right) at arc <paramref name="frameM"/> of the drawing frame.</summary>
        public static float At(float2[] sides, float frameM, int side)
        {
            float x = math.clamp(frameM / StepM, 0f, sides.Length - 1.001f);
            int i = (int)x;
            return math.lerp(sides[i][side], sides[i + 1][side], x - i);
        }

        /// <summary>Adds the slide's rows from its release to its end, on the drawing frame's own cross lines. Returns their number.</summary>
        public static int Rows(Func<float2, float> h, float2[] path, float2[] sides, float halfM, List<SlideRow> into)
        {
            var f = new SpineFrame(SlidePathRules.Frame(path, halfM));
            float len = SlidePathRules.Length(path);
            int n = (int)math.ceil(len / StepM) + 1;
            for (int i = 0; i < n; i++)
            {
                float at = math.min(len, i * StepM), arc = SlidePathRules.AboveM + at;
                float2 p = f.Point(arc, 0f);
                into.Add(new SlideRow { Mid = new float3(p.x, h(p), p.y), Left = f.Point(arc, -At(sides, arc, 0)), Right = f.Point(arc, At(sides, arc, 1)), AtM = at });
            }
            return n;
        }
    }
}
