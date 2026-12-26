// SkierClear: how a skier's own line passes the things that stand on a run (jumps, rails, halfpipe walls, signs, trees, lift towers).
// The line stays a pure function of the arc: a section of the run names the free gaps beside its things, the skier keeps the gap that the
// middle of its own turns is in, and its turns are moved and, where the gap is narrow, made smaller to fit it. Before and after the
// section the line eases over to it and back. Nothing is saved and nothing is remembered from frame to frame.
// SkierClearBake makes the sections. Pure (Unity.Mathematics), Burst-callable. Gate: tests/TrailBatch TB-KC.
// Engine notes: EngineNotes/SkierClear.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A stretch of a run with something in the way.</summary>
    public struct ClearSection
    {
        public float A, B;           // the arcs it begins and ends at
        public float Before, After;  // and this much more on both sides has to fit its gap too (a row in parts)
        public float UMin, UMax;     // the usable half widths in it
        public int Gap, Gaps;        // its free gaps, left to right
        public int Lead;             // it stands close to a halfpipe, and the way through that one (so many sections on) decides its gap; 0 = none
        public float LeadAt;         // the pipe's axis at this section; without a pipe: how far a skier can move over since the last section
        public bool Pipe;            // it is a halfpipe, or follows one
        public bool Spread;          // it follows one from farther away: only the gap is decided, the skiers use all of it
        public float4 Track;         // the middle line its gaps are measured from (a halfpipe's axis; 0 = the spine): a cubic over [A, B]
        public float TrackMin, TrackMax, TrackMean;
    }

    /// <summary>One free gap of a section: offsets for a skier's middle, right positive.</summary>
    public struct ClearGap
    {
        public float Lo, Hi;
        public float From, To;       // lines whose middle is in here take this gap (up to the middle of the thing beside it)
    }

    public interface IClearSource
    {
        int Count { get; }
        ClearSection Section(int i);
        ClearGap Gap(int i);
    }

    /// <summary>No sections (a run with nothing in the way).</summary>
    public struct NoClear : IClearSource
    {
        public int Count => 0;
        public ClearSection Section(int i) => default;
        public ClearGap Gap(int i) => default;
    }

    /// <summary>One section as one skier passes it: the offset becomes Track + Q + K x (its own offset).</summary>
    public struct ClearPass
    {
        public float A, B, RampM, K, Q;
        public float Lo, Hi, Aside;    // where its turns lie, from the track; how far their middle is moved
        public float4 Track;
        public bool There, On;       // a section of this path; this skier has to move for it
    }

    /// <summary>What a skier needs near one arc: the passes behind, at and ahead of it, and the rest of an old line it still leaves.</summary>
    public struct ClearNear
    {
        public ClearPass Prev, Here, Next;
        public float HereB;
        public float EaseM, EaseSlope, EaseS;
        public SkiStop Stop;         // its stop on this run (SkiStopRules)
        public bool Any;

        public bool Eases => EaseM != 0f || EaseSlope != 0f;
    }

    public static class SkierClear
    {
        /// <summary>The points of one pose lie this far around the skier's arc: SkiCarrierRules.PoseWindowM and one step of StepM at most.</summary>
        public const float WindowM = 5f, StepM = 2f;

        /// <summary>Before and after its section a track goes on straight and levels out within about this (m).</summary>
        private const float TrackOutM = 12f;

        /// <summary>The line eases to a gap over this much run per meter it moves aside, and at least and at most this long.</summary>
        public const float RampPerM = 6f, RampMinM = 25f, RampMaxM = 90f;

        /// <summary>In a gap too narrow for its turns a skier uses this share of it, so lines still differ by where they lie.</summary>
        private const float Fill = 0.72f;

        /// <summary>Skiers who come out of a halfpipe all in its middle part to both sides of a thing whose middle is this close, when the
        /// other side is not farther than PartWayM (m).</summary>
        private const float PartM = 3f, PartWayM = 8.2f;

        /// <summary>A line that changed under a skier (a jump that was built) is left over this length.</summary>
        public const float EaseLenM = 45f;

        /// <summary>The curve of every move aside: no jump in offset, speed or acceleration.</summary>
        public static float Smooth(float t)
        {
            t = math.saturate(t);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        /// <summary>A skier's own offset (m), without the taper to the run's end: a fork that cuts the path must not change the gap.</summary>
        public static float Own(in SkiLine line, float startS, float s, float usableHalfM)
        {
            float wave = math.max(1f, line.WaveM);
            float fade = math.saturate((s - startS) / (0.5f * wave));
            return (line.LaneFrac + line.AmpFrac * fade * math.sin(2f * math.PI * (s - startS) / wave + line.Phase)) * usableHalfM;
        }

        /// <summary>The least and most of sin over an interval of phases.</summary>
        private static float2 SinRange(float p0, float p1)
        {
            float a = math.sin(p0), b = math.sin(p1);
            float lo = math.min(a, b), hi = math.max(a, b);
            const float turn = 2f * math.PI;
            if (math.ceil((p0 - 0.25f * turn) / turn) * turn + 0.25f * turn <= p1)
                hi = 1f;
            if (math.ceil((p0 - 0.75f * turn) / turn) * turn + 0.75f * turn <= p1)
                lo = -1f;
            return new float2(lo, hi);
        }

        /// <summary>How a skier passes section <paramref name="i"/>.</summary>
        public static ClearPass PassOf<T>(ref T source, int i, in SkiLine line, float startS) where T : struct, IClearSource
        {
            ClearSection c = source.Section(i);
            if (c.Lead == 0)
                return PassOf(ref source, c, line, startS, false, float2.zero);
            if (!c.Pipe)
                return Chained(ref source, i, line, startS);
            ClearSection pipe = source.Section(i + c.Lead);
            if (pipe.B < startS)
                return PassOf(ref source, c, line, startS, false, float2.zero);
            ClearPass p = PassOf(ref source, pipe, line, startS, false, float2.zero);
            return PassOf(ref source, c, line, startS, true, c.LeadAt + new float2(p.Lo, p.Hi), p.On && !c.Spread);
        }

        /// <summary>Things so close after each other that a skier can move over by LeadAt only from one to the next: from the first of them on
        /// it stays near the way past the last one. SkierClearBake keeps such chains short.</summary>
        private static ClearPass Chained<T>(ref T source, int i, in SkiLine line, float startS) where T : struct, IClearSource
        {
            int k = i;
            while (k > 0 && source.Section(k).Lead == -1 && !source.Section(k).Pipe && source.Section(k - 1).B >= startS)
                k--;
            ClearSection was = source.Section(k);
            ClearPass p = was.Pipe && was.Lead != 0 ? PassOf(ref source, k, line, startS) : PassOf(ref source, was, line, startS, false, float2.zero);
            while (k < i)
            {
                ClearSection c = source.Section(++k);
                ClearPass q = PassOf(ref source, c, line, startS, false, float2.zero);
                float from = 0.5f * (p.Lo + p.Hi) + was.TrackMean, more = 0.5f * (q.Lo + q.Hi) + c.TrackMean - from;
                if (math.abs(q.Aside - p.Aside) > 0.6f * c.LeadAt && math.abs(more) > c.LeadAt)
                    q = PassOf(ref source, c, line, startS, true, from + 0.5f * new float2(q.Lo - q.Hi, q.Hi - q.Lo), true, math.clamp(more, -c.LeadAt, c.LeadAt));
                was = c;
                p = q;
            }
            return p;
        }

        private static int GapAt<T>(ref T source, in ClearSection c, float rel) where T : struct, IClearSource
        {
            int k = c.Gap;
            while (k < c.Gap + c.Gaps - 1 && rel >= source.Gap(k).To)
                k++;
            return k;
        }

        private static ClearPass PassOf<T>(ref T source, in ClearSection c, in SkiLine line, float startS, bool led, float2 want, bool moved = false, float back = 0f) where T : struct, IClearSource
        {
            var p = new ClearPass { A = c.A, B = c.B, K = 1f, There = c.B >= startS };
            if (c.Gaps == 0 || !p.There)
                return p;
            float wave = math.max(1f, line.WaveM), w = 2f * math.PI / wave;
            float2 r = line.LaneFrac + line.AmpFrac * SinRange(w * (math.max(c.A - c.Before, startS) - startS) + line.Phase, w * (c.B + c.After - startS) + line.Phase);
            if (c.A - c.Before < startS + 0.5f * wave)   // the turns still fade in: anything between the lane and the full turn
                r = new float2(math.min(r.x, line.LaneFrac), math.max(r.y, line.LaneFrac));
            r = new float2(math.min(r.x * c.UMin, r.x * c.UMax), math.max(r.y * c.UMin, r.y * c.UMax));
            float mid = 0.5f * (r.x + r.y), half = 0.5f * (r.y - r.x), asked = led && !c.Spread ? 0.5f * (want.y - want.x) : half;
            float rel = (led ? 0.5f * (want.x + want.y) : mid) - c.TrackMean;
            p.Lo = r.x - c.TrackMean;
            p.Hi = r.y - c.TrackMean;
            int k = GapAt(ref source, c, rel);
            if (led && c.Pipe && c.Gaps > 1)
            {
                int other = GapAt(ref source, c, rel + PartM * math.sin(line.Phase));
                if (other != k && math.max(source.Gap(other).Lo - rel, rel - source.Gap(other).Hi) < PartWayM)
                    k = other;
            }
            ClearGap g = source.Gap(k);
            bool left = g.From > -1e5f, right = g.To < 1e5f;   // a thing on this side, not the edge of the run
            if (!moved && (!left || r.x - c.TrackMax >= g.Lo) && (!right || r.y - c.TrackMin <= g.Hi))
                return p;
            float room = 0.5f * (g.Hi - g.Lo), h = math.min(math.min(half, asked), Fill * room);
            float lo = g.Lo + h, hi = g.Hi - h, to;
            if (moved)
                to = math.clamp(rel + back, lo, hi);
            else if (c.Spread)
                to = math.lerp(lo, hi, math.saturate(0.5f + 0.5f * mid / math.max(1f, c.UMax)));
            else if (left && right)
                to = math.lerp(lo, hi, math.saturate((rel - g.From) / math.max(0.1f, g.To - g.From)));
            else
            {
                // near the thing the lines close up a little more than needed: they stay in order and side by side, not on one line
                to = rel;
                if (left)
                {
                    float d = math.min(hi - lo, 2f * (lo - g.From));
                    if (rel < lo + d)
                        to = lo + d * math.saturate((rel - g.From) / math.max(0.1f, lo + d - g.From));
                }
                else if (right)
                {
                    float d = math.min(hi - lo, 2f * (g.To - hi));
                    if (rel > hi - d)
                        to = hi - d * math.saturate((g.To - rel) / math.max(0.1f, g.To - hi + d));
                }
                to = math.clamp(to, lo, hi);
            }
            p.On = true;
            p.K = half > 1e-3f ? h / half : 1f;
            p.Q = to - p.K * mid;
            p.Lo = to - h;
            p.Hi = to + h;
            p.Aside = to + c.TrackMean - mid;
            float asideM = math.abs(p.Aside) + (1f - p.K) * half;
            p.Track = c.Track;
            p.RampM = math.clamp(RampPerM * asideM, RampMinM, RampMaxM);
            return p;
        }

        /// <summary>The passes around arc s (binary search, then three sections).</summary>
        public static ClearNear Near<T>(ref T source, in SkiLine line, in SkiPath path, float s) where T : struct, IClearSource
        {
            var near = new ClearNear();
            int n = source.Count;
            near.HereB = float.MaxValue;
            if (n == 0)
                return near;
            s = math.clamp(s, path.SStart, path.SEnd);
            int lo = 0, hi = n;
            while (lo < hi)
            {
                int m = (lo + hi) >> 1;
                if (source.Section(m).B >= s - WindowM)
                    hi = m;
                else
                    lo = m + 1;
            }
            if (lo > 0)
            {
                ClearSection c = source.Section(lo - 1);
                if (s - c.B < 2f * RampMaxM && (lo == n || s - WindowM < source.Section(lo).A))   // inside a section only that one counts
                    near.Prev = PassOf(ref source, lo - 1, line, path.SStart);
            }
            if (lo < n)
            {
                ClearSection c = source.Section(lo);
                near.HereB = c.B;
                if (c.A - s < 2f * RampMaxM)
                    near.Here = PassOf(ref source, lo, line, path.SStart);
                if (lo + 1 < n && s + WindowM > c.B && source.Section(lo + 1).A - s < 2f * RampMaxM)
                    near.Next = PassOf(ref source, lo + 1, line, path.SStart);
            }
            near.Any = near.Prev.On || near.Here.On || near.Next.On;
            return near;
        }

        /// <summary>A line that is moved aside stays on the run: beyond the usable width it bends softly to at most 1 m more. The lines of a
        /// free run never reach that.</summary>
        public static float Edge(float x, float usableHalfM)
        {
            float over = math.abs(x) - usableHalfM;
            if (over <= 0f)
                return x;
            return math.sign(x) * (usableHalfM + (over < 2f ? over - 0.25f * over * over : 1f));
        }

        /// <summary>How far the pass moves the skier aside at s.</summary>
        private static float Aside(in ClearPass p, float s, float own)
        {
            if (!p.On)
                return 0f;
            return TrackAt(p.Track, p.A, p.B, s) + p.Q + (p.K - 1f) * own;
        }

        public static float TrackAt(float4 c, float a, float b, float s)
        {
            float len = math.max(1f, b - a), x = math.saturate((s - a) / len);
            float at = c.x + x * (c.y + x * (c.z + x * c.w));
            float outM = s < a ? s - a : s > b ? s - b : 0f;
            if (outM != 0f)
                at += (c.y + x * (2f * c.z + 3f * x * c.w)) / len * outM / (1f + math.abs(outM) / TrackOutM);
            return at;
        }

        private static float Between(in ClearPass a, in ClearPass b, float s, float own)
        {
            if (!a.On && !b.On)
                return 0f;
            float d = a.There && b.There ? math.max(0.1f, b.A - a.B) : float.MaxValue;
            float ea = Aside(a, s, own), eb = Aside(b, s, own);
            float ra = a.On ? math.min(a.RampM, d) : 0f, rb = b.On ? math.min(b.RampM, d) : 0f;
            if (ra + rb > d)
                return math.lerp(ea, eb, Smooth((s - a.B) / d));
            if (b.On && s > b.A - rb)
                return eb * Smooth((s - b.A + rb) / rb);
            return a.On ? ea * (1f - Smooth((s - a.B) / ra)) : 0f;
        }

        /// <summary>How far the skier is moved aside at s (m), to add to its own offset; <paramref name="own"/> = Own there.</summary>
        public static float Shift(in ClearNear near, float s, float own)
        {
            float shift = 0f;
            if (near.Any)
                shift = s <= near.HereB ? Between(near.Prev, near.Here, s, own) : Between(near.Here, near.Next, s, own);
            if (near.Eases)
            {
                float x = s - near.EaseS;
                shift += (near.EaseM + near.EaseSlope * x) * (1f - Smooth(x / EaseLenM));
            }
            return shift;
        }

        /// <summary>The ease of a skier who stands at a point and goes on from arc s (EaseM; EaseS = s).</summary>
        public static float EaseFrom<TSpine>(ref TSpine spine, in SkiLine line, in SkiPath path, float s, float2 at) where TSpine : ISpineSource
        {
            float toEndM = path.SEnd - s;
            if (toEndM < 0.5f * SkiCarrierRules.LaneTaperM)
                return 0f;   // the line runs into the spine there
            spine.Sample(s, out float2 p, out float2 t, out float half);
            float beside = math.dot(at - p, new float2(t.y, -t.x)), usable = SkiCarrierRules.UsableHalfWidth(half);
            float taper = math.smoothstep(0f, 1f, math.saturate(toEndM / SkiCarrierRules.LaneTaperM));
            return (math.clamp(beside, -usable - 2f, usable + 2f) - SkiCarrierRules.Lateral(line, path, s, usable)) / taper;
        }

        /// <summary>One skier's shift at s and its slope, with the rest of an old line.</summary>
        public static float2 ShiftAndSlope<TSpine, T>(ref TSpine spine, ref T source, in SkiLine line, in SkiPath path, float s, float easeM, float easeSlope, float easeS)
            where TSpine : ISpineSource where T : struct, IClearSource
        {
            s = math.clamp(s, path.SStart, path.SEnd);
            ClearNear near = Near(ref source, line, path, s);
            near.EaseM = easeM;
            near.EaseSlope = easeSlope;
            near.EaseS = easeS;
            float3 at = 0f;
            for (int k = 0; k < 3; k++)
            {
                float x = s + k - 1f;
                spine.Sample(x, out _, out _, out float half);
                at[k] = Shift(near, x, Own(line, path.SStart, x, SkiCarrierRules.UsableHalfWidth(half)));
            }
            return new float2(at.y, 0.5f * (at.z - at.x));
        }
    }
}
