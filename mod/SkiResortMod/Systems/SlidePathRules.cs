// A slide's path: one line from the terrain for the cloud, the drawn slide, the damage corridor, the roads and the closed trails.
// Pure: System + Unity.Mathematics + TrailRules. Tests: TrailBatch AV-P*.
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
        public const float TrailFan = 1.25f;         // a slide is at most this much wider than the trail at its release (the forest holds it)
        public const float LegacyZoneM = 30f;        // a saved span without a slide record starts this far under its release

        /// <summary>The higher one of the start zone's two ends: the release (a trail drawn uphill has it at the later point).</summary>
        public static float2 UpperEnd(Func<float2, float> h, float2 a, float2 b) => h(b) > h(a) ? b : a;

        /// <summary>The downhill gradient (plan direction, its length = the grade) at <paramref name="p"/>, read over +-<paramref name="windowM"/>.</summary>
        public static float2 Downhill(Func<float2, float> h, float2 p, float windowM = GradientM)
        {
            float2 e1 = new float2(windowM, 0f), e2 = new float2(0f, windowM);
            float2 g = -new float2(h(p + e1) - h(p - e1), h(p + e2) - h(p - e2)) / (2f * windowM);
            return math.all(math.isfinite(g)) ? g : float2.zero;
        }

        /// <summary>The path's plan points from <paramref name="release"/> on, about StepM apart, at least <paramref name="lengthM"/> long
        /// (no end rule: End). A longer path starts with the same points as a shorter one. Null without a slope at the release.</summary>
        public static float2[] Walk(Func<float2, float> h, float2 release, float lengthM)
        {
            float2 d = math.normalizesafe(Downhill(h, release));
            if (math.lengthsq(d) < 0.5f || !math.all(math.isfinite(release)))
                return null;
            int n = (int)math.ceil(math.max(0f, lengthM) / StepM) + 1, all = n + 2 * SmoothSteps + 2;
            var raw = new float2[all];
            raw[0] = release;
            for (int i = 1; i < all; i++)
            {
                float2 g = Downhill(h, raw[i - 1] + 0.5f * StepM * d);
                d = math.normalizesafe(d + StepM / TurnM * g, d);
                raw[i] = raw[i - 1] + StepM * d;
            }
            var pts = new List<float2>(n + 4) { release };
            float run = 0f;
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
                run += math.distance(pts[pts.Count - 1], p);
                pts.Add(p);
            }
            return pts.ToArray();
        }

        /// <summary>Where a slide of at most <paramref name="maxM"/> ends on <paramref name="path"/> (m along it), by the end rule in the
        /// file header. <paramref name="y"/> = the heights at the path's points.</summary>
        public static float End(float2[] path, float[] y, float maxM)
        {
            float[] arc = TrailRules.Arc(path);
            float len = math.min(maxM, arc[arc.Length - 1]), low = y[0];
            int back = 0;
            for (int i = 1; i < path.Length && arc[i] <= len; i++)
            {
                if (!math.isfinite(y[i]) || y[i] > low + RiseM)
                    return arc[i - 1];
                low = math.min(low, y[i]);
                while (back + 1 < i && arc[i] - arc[back + 1] >= FlatWindowM)
                    back++;
                if (arc[back] >= StartZoneM && arc[i] - arc[back] >= FlatWindowM && (y[back] - y[i]) / (arc[i] - arc[back]) < FlatGrade)
                    return arc[i];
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

        /// <summary>The damage corridor's line: the path from the start zone's end on.</summary>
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
        /// reach this trail.</summary>
        public static bool Span(TrailShape trail, float2[] path, float halfM, out float fromM, out float toM)
        {
            fromM = float.PositiveInfinity;
            toM = float.NegativeInfinity;
            if (trail == null || trail.Count < 2 || path == null || path.Length == 0)
                return false;
            HazardSlideRules.CorridorBounds(path, halfM, out float2 lo, out float2 hi);
            float[] arc = TrailRules.Arc(trail.Pos);
            float len = arc[arc.Length - 1];
            int j = 0;
            for (float s = 0f; ; s = math.min(len, s + 2f))
            {
                while (j + 2 < trail.Count && arc[j + 1] < s)
                    j++;
                float t = math.saturate((s - arc[j]) / math.max(1e-4f, arc[j + 1] - arc[j]));
                float2 p = math.lerp(trail.Pos[j], trail.Pos[j + 1], t);
                float half = 0.5f * math.lerp(trail.Width[j], trail.Width[j + 1], t);
                float reach = halfM + math.max(0f, half - TouchM);
                if (math.all(p >= lo - half) && math.all(p <= hi + half) && HazardSlideRules.PolylineDist2(path, p) <= reach * reach)
                {
                    fromM = math.min(fromM, s);
                    toM = math.max(toM, s);
                }
                if (s >= len)
                    break;
            }
            if (!(toM >= fromM))
                return false;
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
