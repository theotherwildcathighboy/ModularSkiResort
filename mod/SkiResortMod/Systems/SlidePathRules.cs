// A slide's path: one line from the terrain for the cloud, the drawn slide, the damage corridor, the roads and the closed trails.
// Pure: System + Unity.Mathematics + TrailRules. Tests: TrailBatch AV-P*. WalkInto and EndOf also run in the map scan's Burst job (AV-M*).
//   Path    from the release point (the higher end of the trail's start zone) down the real slope, off the trail where the slope goes.
//           Every StepM the direction turns toward the downhill gradient in proportion to the grade, so a flat bench or a cat track
//           across the slope hardly turns it; then a smoothing over +-SmoothSteps takes out the small gullies.
//   End     the first FlatWindowM under FlatGrade below the start zone, a rise of RiseM over the lowest point, or the length asked for.
// The numbers and the measurements: EngineNotes/SlidePathRules.md.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The terrain a slide runs on: a function on the main thread, a copied grid in the map scan's job.</summary>
    internal interface ISlideGround
    {
        float At(float2 p);
    }

    /// <summary>A buffer of points for WalkInto and EndOf (an array, or a job's native memory).</summary>
    internal interface ISlidePoints
    {
        float2 this[int i] { get; set; }
    }

    internal struct FuncGround : ISlideGround
    {
        public Func<float2, float> H;
        public float At(float2 p) => H(p);
    }

    internal struct SlideArray : ISlidePoints
    {
        public float2[] A;
        public float2 this[int i] { get => A[i]; set => A[i] = value; }
    }

    internal static class SlidePathRules
    {
        public const float StepM = 4f;               // the walk's step
        public const float GradientM = 16f;          // the slope is read over +-this
        public const float TurnM = 3f;               // the momentum: at grade g the direction turns by g / TurnM per meter toward the fall line
        public const int SmoothSteps = 5;            // the smoothing reaches this many steps each way (+-20 m)
        public const float FlatGrade = HazardSlideRules.RunoutFlatGrade, FlatWindowM = HazardSlideRules.RunoutWindowM;
        public const float StartZoneM = AvalancheSizeRules.SlideStartZoneM;         // the start zone along the path, before the runout counts
        public const float RiseM = 4f;               // the snow does not climb higher than this over its lowest point
        public const float MinPathM = 30f;           // a shorter path is no slide
        public const float AboveM = 18f, BelowM = 14f;   // the drawing frame goes on this far above the crown and below the toe
        public const float TouchM = 3f;              // the debris closes another trail when it reaches this far past the trail's edge
        public const float SpanStepM = 2f;           // Span looks at a trail every so many meters
        public const float TrailFan = 1.25f;         // a slide is at most this much wider than the trail at its release (the forest holds it)
        public const float LegacyZoneM = 30f;        // a saved span without a slide record starts this far under its release

        /// <summary>The higher one of the start zone's two ends: the release (a trail drawn uphill has it at the later point).</summary>
        public static float2 UpperEnd(Func<float2, float> h, float2 a, float2 b) => h(b) > h(a) ? b : a;

        /// <summary>The downhill gradient (plan direction, its length = the grade) at <paramref name="p"/>, read over +-<paramref name="windowM"/>.</summary>
        public static float2 Downhill(Func<float2, float> h, float2 p, float windowM = GradientM)
        {
            var g = new FuncGround { H = h };
            return Downhill(ref g, p, windowM);
        }

        public static float2 Downhill<G>(ref G h, float2 p, float windowM) where G : struct, ISlideGround
        {
            float2 e1 = new float2(windowM, 0f), e2 = new float2(0f, windowM);
            float2 g = -new float2(h.At(p + e1) - h.At(p - e1), h.At(p + e2) - h.At(p - e2)) / (2f * windowM);
            return math.all(math.isfinite(g)) ? g : float2.zero;
        }

        /// <summary>The points WalkInto needs in its raw buffer (and at most writes to the other one) for this length.</summary>
        public static int WalkPoints(float lengthM) => (int)math.ceil(math.max(0f, lengthM) / StepM) + 1 + 2 * SmoothSteps + 2;

        /// <summary>The path's plan points from <paramref name="release"/> on, about StepM apart, at least <paramref name="lengthM"/> long
        /// (no end rule: End). A longer path starts with the same points as a shorter one. Null without a slope at the release.</summary>
        public static float2[] Walk(Func<float2, float> h, float2 release, float lengthM)
        {
            var ground = new FuncGround { H = h };
            var raw = new SlideArray { A = new float2[WalkPoints(lengthM)] };
            var pts = new SlideArray { A = new float2[raw.A.Length] };
            int n = WalkInto(ref ground, release, lengthM, ref raw, ref pts);
            if (n == 0)
                return null;
            Array.Resize(ref pts.A, n);
            return pts.A;
        }

        /// <summary>Walk into <paramref name="pts"/>, with <paramref name="raw"/> as scratch (WalkPoints each). Returns the number of
        /// points, 0 without a slope at the release.</summary>
        public static int WalkInto<G, P>(ref G h, float2 release, float lengthM, ref P raw, ref P pts) where G : struct, ISlideGround where P : struct, ISlidePoints
        {
            if (!math.all(math.isfinite(release)))
                return 0;
            float2 d = math.normalizesafe(Downhill(ref h, release, GradientM));
            if (math.lengthsq(d) < 0.5f)
                return 0;
            int all = WalkPoints(lengthM);
            float2 at = release;
            raw[0] = at;
            for (int i = 1; i < all; i++)
            {
                float2 g = Downhill(ref h, at + 0.5f * StepM * d, GradientM);
                d = math.normalizesafe(d + StepM / TurnM * g, d);
                at += StepM * d;
                raw[i] = at;
            }
            pts[0] = release;
            int n = 1;
            float run = 0f;
            float2 last = release;
            for (int i = 1; i + SmoothSteps < all && run < lengthM; i++)
            {
                int k = math.min(SmoothSteps, i);
                float2 sum = float2.zero;
                float w = 0f;
                for (int j = -k; j <= k; j++)
                {
                    float c = 1f + math.cos(math.PI * j / (k + 1));
                    sum += c * raw[i + j];
                    w += c;
                }
                float2 p = sum / w;
                run += math.distance(last, p);
                pts[n++] = p;
                last = p;
            }
            return n;
        }

        /// <summary>Where a slide of at most <paramref name="maxM"/> ends on <paramref name="path"/> (m along it), by the end rule in the
        /// file header. <paramref name="y"/> = the heights at the path's points.</summary>
        public static float End(float2[] path, float[] y, float maxM)
        {
            float[] arc = TrailRules.Arc(path);
            var line = new SlideArray { A = new float2[path.Length] };
            for (int i = 0; i < path.Length; i++)
                line.A[i] = new float2(arc[i], y[i]);
            return EndOf(ref line, path.Length, maxM);
        }

        /// <summary>End on the path's profile: <paramref name="line"/>[i] = the distance along the path and the height at point i.</summary>
        public static float EndOf<P>(ref P line, int count, float maxM) where P : struct, ISlidePoints
        {
            float len = math.min(maxM, line[count - 1].x), low = line[0].y;
            int back = 0;
            for (int i = 1; i < count && line[i].x <= len; i++)
            {
                float2 at = line[i];
                if (!math.isfinite(at.y) || at.y > low + RiseM)
                    return line[i - 1].x;
                low = math.min(low, at.y);
                while (back + 1 < i && at.x - line[back + 1].x >= FlatWindowM)
                    back++;
                float2 from = line[back];
                if (from.x >= StartZoneM && at.x - from.x >= FlatWindowM && (from.y - at.y) / (at.x - from.x) < FlatGrade)
                    return at.x;
            }
            return len;
        }

        /// <summary>The path's first <paramref name="lengthM"/> (the last point set on that length).</summary>
        public static float2[] Cut(float2[] path, float lengthM)
        {
            float[] arc = TrailRules.Arc(path);
            float len = math.min(lengthM, arc[arc.Length - 1]);
            var p = new List<float2>(path.Length);
            for (int i = 0; i < path.Length && arc[i] < len - 0.05f; i++)
                p.Add(path[i]);
            p.Add(TrailRules.PointAt(path, arc, len));
            return p.ToArray();
        }

        /// <summary>A new slide's path of at most <paramref name="maxM"/> from <paramref name="release"/>: Walk to its End. Null where none runs.</summary>
        public static float2[] Path(Func<float2, float> h, float2 release, float maxM)
        {
            float2[] walk = Walk(h, release, maxM);
            if (walk == null)
                return null;
            var y = new float[walk.Length];
            for (int i = 0; i < y.Length; i++)
                y[i] = h(walk[i]);
            float len = End(walk, y, maxM);
            return len >= MinPathM ? Cut(walk, len) : null;
        }

        /// <summary>A saved slide's path: Walk again from its release, its own length.</summary>
        public static float2[] Saved(Func<float2, float> h, float2 release, float lengthM)
        {
            float2[] walk = Walk(h, release, lengthM);
            return walk == null ? null : Cut(walk, lengthM);
        }

        /// <summary>The slide of debris saved without a record (1.0.0 to 1.1.3): the span <paramref name="fromM"/>..<paramref name="toM"/> along
        /// <paramref name="trail"/>'s spine lay LegacyZoneM under its start zone's upper end. The release is the higher end of that zone.</summary>
        public static void Legacy(Func<float2, float> h, TrailShape trail, float fromM, float toM, out float2 release, out float lengthM, out float halfM)
        {
            float[] arc = TrailRules.Arc(trail.Pos);
            float2 a = TrailRules.PointAt(trail.Pos, arc, math.max(0f, fromM - LegacyZoneM)), b = TrailRules.PointAt(trail.Pos, arc, fromM);
            release = UpperEnd(h, a, b);
            lengthM = math.max(MinPathM, toM - fromM + LegacyZoneM);
            TrailRules.DistanceToSpine(trail, release, out _, out float width);
            halfM = HalfWidth(AvalancheSlabRules.DepositHalfCap(lengthM), 0.5f * width);
        }

        /// <summary>The path's length (m).</summary>
        public static float Length(float2[] path)
        {
            float l = 0f;
            for (int i = 1; path != null && i < path.Length; i++)
                l += math.distance(path[i - 1], path[i]);
            return l;
        }

        /// <summary>The start zone's length on a slide <paramref name="lengthM"/> long, so that the drawn crown lies on the release
        /// (AvalancheLookRules.StartZone over the rest).</summary>
        public static float ZoneOf(float lengthM) =>
            math.min(0.6f * math.max(0f, lengthM), (AvalancheLookRules.StartZoneM + AvalancheLookRules.StartZoneSpanShare * math.max(0f, lengthM)) /
                                                   (1f + AvalancheLookRules.StartZoneSpanShare));

        /// <summary>The line a slide does its damage from: the path from the start zone's end on (how wide: SlideSnow).</summary>
        public static float2[] Runout(float2[] path)
        {
            float[] arc = TrailRules.Arc(path);
            float from = ZoneOf(arc[arc.Length - 1]);
            var p = new List<float2> { TrailRules.PointAt(path, arc, from) };
            for (int i = 0; i < path.Length; i++)
                if (arc[i] > from + 0.05f)
                    p.Add(path[i]);
            return p.ToArray();
        }

        /// <summary>The slide's own drawing frame: the path with AboveM above the release and BelowM below the toe, as wide as the
        /// deposit (<paramref name="halfM"/>) plus the side inset. The release lies at arc AboveM.</summary>
        public static TrailShape Frame(float2[] path, float halfM)
        {
            int n = path.Length;
            var s = new TrailShape(n + 2);
            float2 up = math.normalizesafe(path[0] - path[math.min(n - 1, 2)]), down = math.normalizesafe(path[n - 1] - path[math.max(0, n - 3)]);
            s.Pos[0] = path[0] + AboveM * up;
            Array.Copy(path, 0, s.Pos, 1, n);
            s.Pos[n + 1] = path[n - 1] + BelowM * down;
            for (int i = 0; i < s.Width.Length; i++)
                s.Width[i] = 2f * (halfM + AvalancheSlabRules.WallInsetM);
            return s;
        }

        /// <summary>A slide's half width (its deposit): <paramref name="capM"/>, at most TrailFan x the trail's half width at the release.</summary>
        public static float HalfWidth(float capM, float trailHalfM) =>
            math.min(capM, math.max(AvalancheSlabRules.HalfMinM, TrailFan * math.max(0f, trailHalfM)));

        /// <summary>The stretch of <paramref name="trail"/>'s spine (m) the slide covers: from the first to the last point where the slide
        /// (<paramref name="path"/>, <paramref name="halfM"/> wide each way) reaches TouchM or more past the trail's edge. False: it does not
        /// reach this trail. Looked at every SpanStepM, from both ends inward to the first place that the slide reaches, and never where the
        /// distance to the slide leaves no room for it.</summary>
        public static bool Span(TrailShape trail, float2[] path, float halfM, out float fromM, out float toM)
        {
            fromM = float.PositiveInfinity;
            toM = float.NegativeInfinity;
            if (trail == null || trail.Count < 2 || path == null || path.Length == 0)
                return false;
            HazardSlideRules.CorridorBounds(path, 0f, out float2 lo, out float2 hi);
            float[] arc = TrailRules.Arc(trail.Pos);
            float len = arc[arc.Length - 1], widest = 0f;
            foreach (float w in trail.Width)
                widest = math.max(widest, w);
            float most = halfM + math.max(0f, 0.5f * widest - TouchM);
            // place i lies SpanStepM * i along the spine, the last one at its end. True: the slide reaches it. Else none of the next `free` places
            // on either side is reached: along the spine the distance to the slide shrinks by no more than the way
            bool Reached(int i, int j, out int free)
            {
                float s = math.min(len, SpanStepM * i), t = math.saturate((s - arc[j]) / math.max(1e-4f, arc[j + 1] - arc[j]));
                float2 p = math.lerp(trail.Pos[j], trail.Pos[j + 1], t);
                float gap = math.length(math.max(0f, math.max(lo - p, p - hi)));   // to the path's box: never more than to the path
                free = 0;
                if (gap <= most)
                {
                    float d2 = HazardSlideRules.PolylineDist2(path, p), reach = halfM + math.max(0f, 0.5f * math.lerp(trail.Width[j], trail.Width[j + 1], t) - TouchM);
                    if (d2 <= reach * reach)
                        return true;
                    gap = math.sqrt(d2);
                }
                if (gap - most > SpanStepM + 0.1f)
                    free = (int)((math.min(gap - most, 1e6f) - 0.1f) / SpanStepM);
                return false;
            }
            int last = (int)math.ceil(len / SpanStepM), first = 0;
            for (int j = 0; ; )
            {
                while (j + 2 < trail.Count && arc[j + 1] < math.min(len, SpanStepM * first))
                    j++;
                if (Reached(first, j, out int free))
                    break;
                first += 1 + free;
                if (first > last)
                    return false;
            }
            int end = last;
            for (int j = trail.Count - 2; end > first; )
            {
                while (j > 0 && arc[j] >= math.min(len, SpanStepM * end))
                    j--;
                if (Reached(end, j, out int free))
                    break;
                end = math.max(first, end - 1 - free);
            }
            fromM = math.min(len, SpanStepM * first);
            toM = math.min(len, SpanStepM * end);
            if (toM - fromM < 2f)
            {
                fromM = math.max(0f, fromM - 1f);   // one sample: a span is never empty
                toM = math.min(len, toM + 1f);
            }
            return true;
        }

        /// <summary>The angles (degrees) between the path and the fall line, one per <paramref name="stepM"/>, where the grade is at least
        /// <paramref name="minGrade"/> (on flat ground there is no fall line to follow): the gate's and the log's measure.</summary>
        public static List<float> Angles(Func<float2, float> h, float2[] path, float windowM, float stepM, float minGrade)
        {
            var a = new List<float>();
            float[] arc = TrailRules.Arc(path);
            float len = arc[arc.Length - 1];
            for (float s = 0.5f * stepM; s < len; s += stepM)
            {
                float2 p = TrailRules.PointAt(path, arc, s);
                float2 dir = TrailRules.PointAt(path, arc, math.min(len, s + 2f)) - TrailRules.PointAt(path, arc, math.max(0f, s - 2f));
                float2 g = Downhill(h, p, windowM);
                if (math.length(g) >= minGrade)
                    a.Add(AvalancheSlabRules.AngleDeg(dir, g));
            }
            return a;
        }
    }
}
