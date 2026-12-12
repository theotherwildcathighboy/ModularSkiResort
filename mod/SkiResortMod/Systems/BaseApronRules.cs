// The base apron. Where a trail ends near a lift station, its snow does not stop as a round tongue 20-80 m short of the station with
// ungroomed ground between. An unjoined trail end within reach of a station (the downhill end near a base station, the uphill end near a
// top station) gets a groomed runout: a second, flat ribbon (TrailRibbonSystem.Apron.cs) laid by TrailRibbonRules.Lay on a derived
// shape. The shape starts under the trail's own end, runs on to the station and flares to the station's keep-clear ring plus WrapM on
// each side. The runouts of one station overlap there, so the base reads as one groomed area around the lift. Nothing is saved: the
// shape follows the trail, the station and the obstacles at every build.
// Rules:
//   * Pick: the nearest station of the end's kind within the reach (BaseReachM, TopReachM) that lies ahead of the end (at most
//     MaxTurnDeg off the end's outward direction).
//   * Shape: UnderOf(...) back along the trail (under its round end and its fray), then a quadratic Bezier that leaves the trail along
//     its own direction and ends TipPastM past the station's center. Under the trail the width is the trail's less 2 x UnderInsetM; the
//     last FlareShare of the curve flares (smoothstep) to 2 x (keep-clear radius + WrapM). A width never exceeds 2 x FoldShare x the
//     local bend radius, so no row folds over its neighbor.
//   * Look: the trail's end segment, always groomed (a base area is groomed whatever the trail is); a flat top at FlatLiftM, under every
//     trail's interior lift, so a trail draws over its apron and its frayed end dissolves into it; a square start (a joined end, no
//     fray: it lies under the trail).
//   * Clip: buildings, at-grade roads, water and tree trunks are holes (ApronClip: a signed distance, negative inside). The spine stops
//     at the first obstacle that may cut it (CutAt: never a tree, never the box that holds the station itself) with a square end, so the
//     groomed snow runs up to a lodge's lot or a road and the clip draws the edge; a runout shorter than MinRunM past the trail's end is
//     dropped.
// Pure: System + Unity.Mathematics. Linked into tests/TrailBatch (TB-BA*).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The obstacles a runout keeps off: boxes (a building's lot, a road piece) and circles (water, a tree trunk), each with
    /// whether it may cut the runout's spine (CutAt).</summary>
    internal sealed class ApronClip
    {
        private const float FarM = 1e6f;
        private readonly List<float4> m_Boxes = new List<float4>();    // center xy, half extents zw (in the box's own frame)
        private readonly List<float2> m_Axis = new List<float2>();     // the box's local x axis (unit)
        private readonly List<bool> m_BoxCuts = new List<bool>();
        private readonly List<float3> m_Circles = new List<float3>();  // center xy, radius z
        private readonly List<bool> m_CircleCuts = new List<bool>();

        public int Boxes => m_Boxes.Count;
        public int Circles => m_Circles.Count;
        public int Count => m_Boxes.Count + m_Circles.Count;

        /// <summary>A box of half extents <paramref name="half"/> around <paramref name="center"/>, its local x axis along
        /// <paramref name="axisX"/>, grown by <paramref name="marginM"/>.</summary>
        public void AddBox(float2 center, float2 axisX, float2 half, float marginM, bool cuts)
        {
            float l = math.length(axisX);
            m_Boxes.Add(new float4(center, math.max(0f, half + marginM)));
            m_Axis.Add(l > 1e-6f ? axisX / l : new float2(1f, 0f));
            m_BoxCuts.Add(cuts);
        }

        /// <summary>A strip of half width <paramref name="halfWidthM"/> along a <paramref name="a"/>-<paramref name="b"/> piece (a road).</summary>
        public void AddStrip(float2 a, float2 b, float halfWidthM, bool cuts)
        {
            float2 d = b - a;
            float l = math.length(d);
            if (!(l > 1e-3f))
            {
                AddCircle(a, halfWidthM, cuts);
                return;
            }
            AddBox(0.5f * (a + b), d / l, new float2(0.5f * l, halfWidthM), 0f, cuts);
        }

        public void AddCircle(float2 center, float radiusM, bool cuts)
        {
            m_Circles.Add(new float3(center, math.max(0f, radiusM)));
            m_CircleCuts.Add(cuts);
        }

        /// <summary>Whether a box (as AddBox, no margin) holds any of <paramref name="points"/>: a lift station's own lot is no obstacle.</summary>
        public static bool HoldsAny(float2 center, float2 axisX, float2 half, IReadOnlyList<float2> points)
        {
            float l = math.length(axisX);
            float2 ax = l > 1e-6f ? axisX / l : new float2(1f, 0f), ay = new float2(-ax.y, ax.x);
            for (int i = 0; points != null && i < points.Count; i++)
            {
                float2 r = points[i] - center;
                if (math.abs(math.dot(r, ax)) <= half.x && math.abs(math.dot(r, ay)) <= half.y)
                    return true;
            }
            return false;
        }

        /// <summary>The signed distance from <paramref name="q"/> to the nearest obstacle (m, negative inside); FarM with none.</summary>
        public float Distance(float2 q) => Distance(q, false);

        /// <summary>Distance over the obstacles that may cut the spine only (<paramref name="cutOnly"/>) or over all of them.</summary>
        public float Distance(float2 q, bool cutOnly)
        {
            float f = FarM;
            for (int i = 0; i < m_Boxes.Count; i++)
            {
                if (cutOnly && !m_BoxCuts[i])
                    continue;
                float4 b = m_Boxes[i];
                float2 ax = m_Axis[i], ay = new float2(-ax.y, ax.x), r = q - b.xy;
                float2 d = math.abs(new float2(math.dot(r, ax), math.dot(r, ay))) - b.zw;
                float sd = math.length(math.max(d, 0f)) + math.min(math.max(d.x, d.y), 0f);
                f = math.min(f, sd);
            }
            for (int i = 0; i < m_Circles.Count; i++)
            {
                if (cutOnly && !m_CircleCuts[i])
                    continue;
                float3 c = m_Circles[i];
                f = math.min(f, math.distance(q, c.xy) - c.z);
            }
            return f;
        }

        /// <summary>A hash of the obstacles (the build key: a road or building added near a runout lays it again).</summary>
        public uint Hash()
        {
            uint h = 2166136261u;
            for (int i = 0; i < m_Boxes.Count; i++)
                h = Mix(Mix(Mix(h, m_Boxes[i].x), m_Boxes[i].y), m_Boxes[i].z + 3f * m_Boxes[i].w);
            for (int i = 0; i < m_Circles.Count; i++)
                h = Mix(Mix(Mix(h, m_Circles[i].x), m_Circles[i].y), m_Circles[i].z);
            return h;
        }

        private static uint Mix(uint h, float v) => (h ^ (uint)(int)math.round(v * 4f)) * 16777619u;
    }

    internal static class BaseApronRules
    {
        public const float BaseReachM = 90f;      // a downhill end within this of a base station's center gets a runout
        public const float TopReachM = 45f;       // an uphill end within this of a top station's center (the unload)
        public const float MaxTurnDeg = 80f;      // the station lies at most this far off the end's outward direction
        public const float WrapM = 9f;            // the runout reaches this far past the station's keep-clear ring on each side
        public const float TipPastM = 14f;        // the spine ends this far past the station's center (inside its ring: the round
                                                  // end's middle comes nearer the station, so the sides wrap it)
        public const float UnderInsetM = 1.5f;    // under the trail the runout stays this far inside each wall (the trail's drawn edge
                                                  // lies 0.15-1.35 m in: the runout never peeks out beside it)
        public const float UnderMarginM = 4f;     // the runout starts this far behind the trail's round end and fray
        public const float UnderMaxShare = 0.6f;  // and at most this share of the trail's length back
        public const float ControlShare = 0.5f;   // the Bezier's control point: this share of the chord along the end's direction
        public const float FlareShare = 0.6f;     // the flare takes the last this share of the curve
        public const float FoldShare = 0.85f;     // a half width stays under this share of the local bend radius
        public const float StepM = 4f;            // the runout's spine points
        public const float MinRunM = 8f;          // a runout cut shorter than this past the trail's end is dropped
        public const float MinWidthM = 6f;        // the trail tool's narrowest width
        public const float CutMarginM = 0.5f;     // the spine stops this far before an obstacle that cuts it (the clip draws the edge)
        /// <summary>The runout's flat top over the terrain (m). Under every trail's interior (TrailRibbonRules.BaseLiftM and up), so a
        /// trail draws over it, and over the outline's EdgeLiftM, so its own feather has room. A skier off the spine stands on the
        /// terrain: the boots sink at most this (plus the seed bias) into the runout's snow.</summary>
        public const float FlatLiftM = 0.07f;
        // ---- obstacles (the system gathers them)
        public const float BuildingMarginM = 0.5f;
        public const float RoadMarginM = 1f;
        public const float TreeClearM = 2f;       // a trunk keeps a well this wide in the groomed snow
        public const float WaterCellM = 4f;       // the water probe grid
        public const float WaterRadiusM = 3f;     // a wet probe is a hole this wide
        public const int MaxObstacles = 768;      // buildings, road pieces and wet probes: a denser area keeps the first this many
        public const int MaxTrees = 600;          // trees, on their own cap

        /// <summary>The station a trail end at <paramref name="endXz"/> (outward direction <paramref name="outward"/>) runs out to: the
        /// nearest of <paramref name="stations"/> within <paramref name="reachM"/> that lies at most MaxTurnDeg off the outward direction
        /// (a station within <paramref name="ringM"/> counts whatever its angle: the end already touches its ring). -1 for none.</summary>
        public static int PickStation(float2 endXz, float2 outward, IReadOnlyList<float2> stations, float reachM, float ringM)
        {
            int best = -1;
            float bd = float.MaxValue, cosMax = math.cos(math.radians(MaxTurnDeg));
            for (int i = 0; stations != null && i < stations.Count; i++)
            {
                float2 to = stations[i] - endXz;
                float d = math.length(to);
                if (!(d <= reachM) || d >= bd)
                    continue;
                if (d > ringM && math.dot(to / d, outward) < cosMax)
                    continue;
                bd = d;
                best = i;
            }
            return best;
        }

        /// <summary>The trail end that runs out to a station of each kind: the downhill end to a base station, the uphill one to a top
        /// station (by the end heights; a flat trail's first point counts as its top, the point order).</summary>
        public static void Ends(float firstHeight, float lastHeight, out int bottomEnd, out int topEnd)
        {
            bool uphill = TrailRules.DrawnUphill(firstHeight, lastHeight);
            bottomEnd = uphill ? 0 : 1;
            topEnd = 1 - bottomEnd;
        }

        /// <summary>How far back along the trail the runout starts: under the round end (the end's half width) and the fray, plus
        /// UnderMarginM, at most UnderMaxShare of the trail.</summary>
        public static float UnderOf(float endHalfM, float trailLenM) =>
            math.min(math.max(endHalfM, TrailRibbonRules.EndFrayM) + UnderMarginM, UnderMaxShare * math.max(0f, trailLenM));

        /// <summary>The trail's full width at arc <paramref name="d"/> (linear between its points).</summary>
        public static float WidthAt(TrailShape s, float[] arc, float d)
        {
            int k = TrailRules.SegmentAt(arc, d);
            float span = arc[k + 1] - arc[k];
            float f = span > 1e-4f ? math.saturate((d - arc[k]) / span) : 0f;
            return math.lerp(s.Width[k], s.Width[k + 1], f);
        }

        /// <summary>The runout of end <paramref name="end"/> (0 the first point, 1 the last) of <paramref name="trail"/> to the station at
        /// <paramref name="station"/> whose keep-clear ring is <paramref name="ringM"/>: the spine in the runout's own order (from under
        /// the trail toward the station). <paramref name="underM"/> = the arc of the trail's end on it. Null when the trail is too short.
        /// <paramref name="stopAt"/>: a point to end the curve at instead (CutAt), with the flare kept.</summary>
        public static TrailShape Runout(TrailShape trail, int end, float2 station, float ringM, out float underM, float2? stopAt = null)
        {
            underM = 0f;
            if (trail == null || trail.Count < 2)
                return null;
            float[] arc = TrailRules.Arc(trail.Pos);
            float len = arc[arc.Length - 1];
            if (!(len >= 4f))
                return null;
            float endArc = end == 1 ? len : 0f;
            underM = UnderOf(0.5f * WidthAt(trail, arc, endArc), len);
            var pos = new List<float2>();
            var wid = new List<float>();
            int nu = math.max(2, (int)math.ceil(underM / StepM) + 1);
            for (int i = 0; i < nu; i++)
            {
                float t = i / (float)(nu - 1);
                float d = end == 1 ? len - underM + underM * t : underM - underM * t;
                pos.Add(TrailRules.PointAt(trail.Pos, arc, d));
                wid.Add(math.max(MinWidthM, WidthAt(trail, arc, d) - 2f * UnderInsetM));
            }
            float2 p0 = pos[pos.Count - 1];
            float w0 = wid[wid.Count - 1];
            float2 outward = -TrailRibbonRules.EndDirection(trail, end);
            float2 toS = station - p0;
            float dS = math.length(toS);
            float2 dir = dS > 1e-3f ? toS / dS : outward;
            float2 target = stopAt ?? station + dir * TipPastM;
            float chord = math.distance(p0, target);
            if (chord > 1e-3f)
            {
                float2 c = p0 + outward * (ControlShare * chord);
                float wT = math.max(w0, 2f * (ringM + WrapM));
                int n = math.max(2, (int)math.ceil(chord / StepM));
                for (int i = 1; i <= n; i++)
                {
                    float t = i / (float)n, u = 1f - t;
                    pos.Add(u * u * p0 + 2f * u * t * c + t * t * target);
                    float f = math.saturate((t - (1f - FlareShare)) / FlareShare);
                    wid.Add(math.lerp(w0, wT, f * f * (3f - 2f * f)));
                }
            }
            var s = new TrailShape(pos.Count);
            for (int i = 0; i < pos.Count; i++)
            {
                s.Pos[i] = pos[i];
                s.Width[i] = wid[i];
            }
            ClampToBends(s);
            return s;
        }

        /// <summary>Caps every width at 2 x FoldShare x the bend radius through the point and its neighbors (the rows of Lay stand
        /// across the spine: wider than the bend, the inner ends of two rows cross and the mesh folds).</summary>
        public static void ClampToBends(TrailShape s)
        {
            for (int i = 1; i + 1 < s.Count; i++)
            {
                float r = BendRadius(s.Pos[i - 1], s.Pos[i], s.Pos[i + 1]);
                if (r < float.MaxValue)
                    s.Width[i] = math.max(MinWidthM, math.min(s.Width[i], 2f * FoldShare * r));
            }
        }

        /// <summary>The radius of the circle through three points (float.MaxValue on a straight line).</summary>
        public static float BendRadius(float2 a, float2 b, float2 c)
        {
            float ab = math.distance(a, b), bc = math.distance(b, c), ca = math.distance(c, a);
            float2 u = b - a, v = c - a;
            float area2 = math.abs(u.x * v.y - u.y * v.x);
            if (!(area2 > 1e-6f))
                return float.MaxValue;
            return ab * bc * ca / (2f * area2);
        }

        /// <summary>The arc (m along the runout) where its spine first comes within CutMarginM of an obstacle that cuts it, searched
        /// from the trail's end (<paramref name="underM"/>) on; -1 when the spine is free.</summary>
        public static float CutAt(TrailShape runout, float underM, ApronClip clip)
        {
            if (runout == null || runout.Count < 2 || clip == null || clip.Count == 0)
                return -1f;
            float[] arc = TrailRules.Arc(runout.Pos);
            float len = arc[arc.Length - 1];
            float prev = underM;
            for (float d = underM; d <= len + 1e-3f; d += 1f)
            {
                float2 p = TrailRules.PointAt(runout.Pos, arc, math.min(d, len));
                if (clip.Distance(p, true) >= CutMarginM)
                {
                    prev = d;
                    continue;
                }
                // the meter step found it: halve down to the arc where the distance falls under the margin
                float lo = prev, hi = math.min(d, len);
                for (int k = 0; k < 10 && d > underM; k++)
                {
                    float mid = 0.5f * (lo + hi);
                    if (clip.Distance(TrailRules.PointAt(runout.Pos, arc, mid), true) < CutMarginM)
                        hi = mid;
                    else
                        lo = mid;
                }
                return d > underM ? lo : d;
            }
            return -1f;
        }

        /// <summary>The runout as laid: Runout, then cut before the first obstacle on its spine (the flare then ends at the cut). Null when
        /// none is left past the trail's end (MinRunM).</summary>
        public static TrailShape Plan(TrailShape trail, int end, float2 station, float ringM, ApronClip clip, out float underM, out bool cut)
        {
            cut = false;
            TrailShape s = Runout(trail, end, station, ringM, out underM);
            if (s == null)
                return null;
            float at = CutAt(s, underM, clip);
            if (at < 0f)
                return s;
            cut = true;
            if (at - underM < MinRunM)
                return null;
            float[] arc = TrailRules.Arc(s.Pos);
            float2 stop = TrailRules.PointAt(s.Pos, arc, at);
            return Runout(trail, end, station, ringM, out underM, stop);
        }

        /// <summary>The segment the runout draws: the trail's end segment, groomed.</summary>
        public static RibbonSegment SegmentOf(RibbonSegment trailEnd)
        {
            RibbonSegment s = trailEnd;
            s.Groomed = true;
            return s;
        }

        /// <summary>The runout's start: square, laid as a joined end with nothing to join (no fray, no lift taper): it lies under the
        /// trail.</summary>
        public static RibbonEnd StartEnd() => new RibbonEnd { Joined = true, ExtendM = 0f, NeighborHalfM = -1000f };

        /// <summary>The runout's far end: round past the station (the ring hides its tip), square where an obstacle cut it.</summary>
        public static RibbonEnd FarEnd(bool cut) => cut ? StartEnd() : default(RibbonEnd);

        /// <summary>The runout's seed (its noise and its overlap bias): per trail and end.</summary>
        public static uint SeedOf(int trailIndex, int end) => (uint)trailIndex * 2654435761u ^ (end == 0 ? 0xA9E0u : 0xA9E1u);
    }
}
