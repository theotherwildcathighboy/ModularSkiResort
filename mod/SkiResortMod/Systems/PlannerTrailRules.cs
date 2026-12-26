// Pure rules of the planner's trails: the Resort Planner (Quick runs, the runs-first realizer) builds spine trails,
// not run areas. One realized element (AutoRun: its centerline top to bottom, and for a piste the half widths per centerline sample that
// made its outline) becomes one trail shape:
//   * The spine runs midway between the walls the realizer marched: point = centerline + left normal x (hl - hr) / 2, width = hl + hr
//     (one width per point, the spine centered). Without per-sample half widths (cat tracks: one ribbon width) the width is the
//     element's area / length.
//   * Points every TrailRules.PointStepM of arc (both ends kept exactly), control nodes at both ends and about every ControlEveryM (the
//     rule of TrailEditRules.FromLine, the grade tool's trail), widths clamped to the trail tool's range.
//   * The kind and flags from the realizer's run kind, the conversion's mapping (TrailConvertRules.TrailKindOf / FlagsOf): a cat track base
//     is TrailCatTrack + FlagTwoWay, a groomed piste TrailGroomed with its snowmaking and lights, an ungroomed one TrailNatural. Never a band
//     pin: a planner trail is rated from its own shape, like a drawn one.
//   * The ends are snapped the way the trail tool snaps a stroke's ends (TrailEditRules.SnapStart / SnapEnd: a lift station within
//     SnapLiftM, a trail's end point within SnapEndM, a spine within half its width + SnapTrailMarginM), in result order, against the plan's
//     other trails and the live ones. So the realizer's junctions (a piste end extended into another run's outline, the pieces of a split
//     source) become trail junctions within TrailEditRules.HoldM (FindJunctions), which the run graph and the signs read. A snapped
//     end replaces the points behind its projection on the spine. A snap that would leave a shape the trail rules refuse is not applied.
//   * An end that skiers still cannot pass then (SkiLinkRules) joins the trail its corridor touches, as the hub's Connect does (JoinEnds).
// No terrain write and no grading anywhere: the realizer's graded elements are painted (the grade tool grades).
// Pure: System, System.Collections.Generic, Unity.Mathematics. Linked into tests/TrailBatch (TB-PL*) and tests/AutoGenBatch (realizer runs).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PlannerTrailRules
    {
        /// <summary>One element's trail shape (see the file header). <paramref name="line"/> = the centerline, top to bottom;
        /// <paramref name="hl"/> / <paramref name="hr"/> = the half widths left / right of the skiing direction per line sample (null, or a
        /// length other than the line's, = use <paramref name="areaM2"/> / <paramref name="lengthM"/> as one width). Null for fewer than two
        /// distinct points.</summary>
        public static TrailShape ShapeOf(float2[] line, float[] hl, float[] hr, float areaM2, float lengthM)
        {
            if (line == null || line.Length < 2)
                return null;
            int n = line.Length;
            bool perPoint = hl != null && hr != null && hl.Length == n && hr.Length == n;
            float uniform = lengthM > 0f && areaM2 > 0f ? areaM2 / lengthM : TrailRules.MinWidthM;
            var mid = new List<float2>(n);
            var wid = new List<float>(n);
            for (int i = 0; i < n; i++)
            {
                float2 p = line[i];
                float w = uniform;
                if (perPoint)
                {
                    float2 t = math.normalizesafe(line[Math.Min(i + 1, n - 1)] - line[Math.Max(i - 1, 0)], new float2(1f, 0f));
                    float2 nl = new float2(-t.y, t.x);
                    float l = Math.Max(0f, SkiMath.Fin(hl[i])), r = Math.Max(0f, SkiMath.Fin(hr[i]));
                    p = line[i] + nl * (0.5f * (l - r));
                    w = l + r;
                }
                if (!math.all(math.isfinite(p)))
                    continue;
                if (mid.Count > 0 && math.distance(mid[mid.Count - 1], p) < 0.01f)
                {
                    wid[wid.Count - 1] = Math.Max(wid[wid.Count - 1], w);
                    continue;
                }
                mid.Add(p);
                wid.Add(w);
            }
            if (mid.Count < 2)
                return null;
            float2[] pts = mid.ToArray();
            float[] arc = TrailRules.Arc(pts);
            float total = arc[arc.Length - 1];
            if (!(total > 0f))
                return null;
            int pc = math.clamp((int)math.ceil(total / TrailRules.PointStepM) + 1, 2, TrailRules.MaxPoints);
            var s = new TrailShape(pc);
            int every = math.max(1, (int)math.round(TrailRules.ControlEveryM / (total / (pc - 1))));
            for (int k = 0; k < pc; k++)
            {
                float d = math.min(total, k * total / (pc - 1));
                s.Pos[k] = TrailRules.PointAt(pts, arc, d);
                s.Width[k] = math.clamp(WidthAt(arc, wid, d), TrailRules.MinWidthM, TrailRules.MaxWidthM);
                s.Flags[k] = k == 0 || k == pc - 1 || k % every == 0 ? TrailRules.PointControl : 0;
            }
            s.Pos[0] = pts[0];
            s.Pos[pc - 1] = pts[pts.Length - 1];
            return s;
        }

        /// <summary>The trail kind of a realized run's features (the conversion's mapping): cat track base -> TrailCatTrack, groomed ->
        /// TrailGroomed, ungroomed -> TrailNatural; unknown features -> TrailUnknown (the run is not built).</summary>
        public static byte KindOf(RunFeatures f)
        {
            if (!f.Known)
                return TrailRules.TrailUnknown;
            if (f.Base == RunBase.CatTrack)
                return TrailRules.TrailCatTrack;
            return f.Groomed ? TrailRules.TrailGroomed : TrailRules.TrailNatural;
        }

        /// <summary>The trail flags of a realized run: its snowmaking and lights (groomed trails and cat tracks only), two-way for a cat
        /// track. Never the band pin, never "signs off" (a planner trail gets its signs).</summary>
        public static int FlagsOf(byte kind, RunFeatures f)
        {
            int flags = 0;
            if (kind == TrailRules.TrailGroomed || kind == TrailRules.TrailCatTrack)
            {
                if (f.Snowmaking)
                    flags |= TrailRules.FlagSnowmaking;
                if (f.Lights)
                    flags |= TrailRules.FlagLights;
            }
            if (kind == TrailRules.TrailCatTrack)
                flags |= TrailRules.FlagTwoWay;
            return flags;
        }

        /// <summary>The build fee of a planned trail: TrailRules.Fee on its shape's plan area (what TrailSystem charges at create). -1 for
        /// no shape or an unknown kind.</summary>
        public static int FeeOf(TrailShape shape, byte kind, int flags) =>
            shape == null || shape.Count < 2 ? -1 : TrailRules.Fee(kind, flags, TrailRules.AreaM2(shape));

        /// <summary>Snaps the ends of every planned shape (in list order) like the trail tool's stroke ends: a start onto an existing lift
        /// top or another trail, an end onto a lift bottom or another trail (the plan's other shapes, as already snapped, then the live
        /// trails). A shape whose snapped version the trail rules refuse keeps its ends. <paramref name="refused"/> (null: none) asks what the
        /// build asks beyond them, the city limits and the major roads: an end whose snap it refuses keeps its place, the other one still snaps.
        /// Null entries are skipped. Returns the number of ends moved. <paramref name="planned"/> is changed in place (snapped shapes are new
        /// objects).</summary>
        public static int SnapEnds(IList<TrailShape> planned, IReadOnlyList<TrailShape> live, IReadOnlyList<float2> liftTops,
                                   IReadOnlyList<float2> liftBottoms, Func<TrailShape, bool> refused = null)
        {
            if (planned == null)
                return 0;
            int np = planned.Count, nl = live == null ? 0 : live.Count;
            var all = new List<TrailShape>(np + nl);
            for (int i = 0; i < np; i++)
                all.Add(planned[i]);
            for (int j = 0; j < nl; j++)
                all.Add(live[j]);
            int moved = 0;
            for (int i = 0; i < np; i++)
            {
                TrailShape s = planned[i];
                if (s == null || s.Count < 2)
                    continue;
                SnapPoint a = TrailEditRules.SnapStart(s.Pos[0], liftTops, all, i);
                SnapPoint b = TrailEditRules.SnapEnd(s.Pos[s.Count - 1], liftBottoms, all, i);
                if (a.Snapped && b.Snapped && math.distance(a.Pos, b.Pos) < TrailRules.MinLengthM)
                    b = SnapPoint.None(s.Pos[s.Count - 1]);   // never pull both ends onto one spot
                if (!a.Snapped && !b.Snapped)
                    continue;
                TrailShape c = Reline(s, a, b);
                if (c == null || TrailRules.Refusal(c) != null)
                    continue;
                if (refused != null && refused(c))
                {
                    if (!a.Snapped || !b.Snapped)
                        continue;
                    SnapPoint a0 = SnapPoint.None(s.Pos[0]), b0 = SnapPoint.None(s.Pos[s.Count - 1]);
                    if (Goes(c = Reline(s, a, b0), refused))
                        b = b0;
                    else if (Goes(c = Reline(s, a0, b), refused))
                        a = a0;
                    else
                        continue;
                }
                planned[i] = c;
                all[i] = c;
                moved += (a.Snapped && math.distance(a.Pos, s.Pos[0]) > 0f ? 1 : 0) + (b.Snapped && math.distance(b.Pos, s.Pos[s.Count - 1]) > 0f ? 1 : 0);
            }
            return moved;
        }

        /// <summary>Passes over the plan at most: a join can move the trail another end was judged against.</summary>
        private const int JoinPasses = 3;
        /// <summary>Trails an end tries at most, nearest first.</summary>
        private const int JoinTries = 3;

        /// <summary>Joins every planned end that skiers cannot pass (SkiLinkRules.Passes) onto a trail its corridor touches, the hub's Connect
        /// (TrailEditRules.JoinLooseEnd), run after SnapEnds. The nearest trail that lets them pass takes it; an end that no join helps keeps its
        /// place. <paramref name="to"/>: Trails, Kinds and Boxes are ignored, the plan's and the live trails take their place.
        /// <paramref name="refused"/>: as in SnapEnds. <paramref name="blocked"/> (null: none): a point no trail may lead over; it is asked for the
        /// points a join moved. Returns the ends joined, <paramref name="left"/> = the ends still loose with a trail in reach.</summary>
        public static int JoinEnds(IList<TrailShape> planned, IReadOnlyList<byte> kinds, IReadOnlyList<TrailShape> live, IReadOnlyList<byte> liveKinds,
                                   SkiLinkInputs to, Func<TrailShape, bool> refused, Func<float2, bool> blocked, out int left)
        {
            left = 0;
            int np = planned?.Count ?? 0, nl = live?.Count ?? 0, joined = 0;
            var all = new List<TrailShape>(np + nl);
            var allKinds = new List<byte>(np + nl);
            for (int i = 0; i < np + nl; i++)
            {
                all.Add(i < np ? planned[i] : live[i - np]);
                allKinds.Add(i < np ? kinds[i] : liveKinds[i - np]);
            }
            List<TrailBox> boxes = TrailBox.Of(all);
            to.Trails = all;
            to.Kinds = allKinds;
            to.Boxes = boxes;
            var hosts = new List<TrailShape>(all.Count);
            for (int pass = 0; pass < JoinPasses; pass++)
            {
                left = 0;
                int before = joined;
                for (int i = 0; i < np; i++)
                    for (int e = 0; e < 2; e++)
                    {
                        TrailShape s = all[i];
                        if (s == null || s.Count < 2 || SkiLinkRules.Passes(s, i, e == 0, to))
                            continue;
                        hosts.Clear();
                        for (int k = 0; k < all.Count; k++)
                            hosts.Add(allKinds[k] == TrailRules.TrailBowl ? null : all[k]);
                        bool near = false, done = false;
                        for (int t = 0; t < JoinTries && !done; t++)
                        {
                            TrailShape c = TrailEditRules.JoinLooseEnd(s, e == 0, hosts, i, out SnapPoint snap, boxes);
                            if (c == null || !snap.Snapped || snap.DistanceM <= TrailEditRules.HoldM)
                                break;
                            near = true;
                            hosts[snap.Target] = null;
                            if (!Goes(c, refused) || Crosses(s, c, blocked) || !SkiLinkRules.Passes(c, i, e == 0, to))
                                continue;
                            all[i] = planned[i] = c;
                            boxes[i] = TrailBox.Of(c);
                            joined++;
                            done = true;
                        }
                        if (near && !done)
                            left++;
                    }
                if (joined == before)
                    break;
            }
            return joined;
        }

        /// <summary>Does the shape lead over a blocked point where <paramref name="old"/> did not have it?</summary>
        private static bool Crosses(TrailShape old, TrailShape s, Func<float2, bool> blocked)
        {
            if (blocked == null)
                return false;
            var had = new HashSet<float2>(old.Pos);
            foreach (float2 p in s.Pos)
                if (!had.Contains(p) && blocked(p))
                    return true;
            return false;
        }

        private static bool Goes(TrailShape c, Func<TrailShape, bool> refused) => c != null && TrailRules.Refusal(c) == null && (refused == null || !refused(c));

        /// <summary>The shape with its ends on the snaps, without a fold: a snapped end replaces the points behind its projection onto the
        /// spine (a start pulled 20 m down a trail drops the points it passed instead of doubling back over them), then the line is
        /// resampled like ShapeOf (widths along the old spine, both ends exact). Null when nothing is left between the ends.</summary>
        private static TrailShape Reline(TrailShape s, SnapPoint a, SnapPoint b)
        {
            float[] arc = TrailRules.Arc(s.Pos);
            float total = arc[arc.Length - 1];
            float s0 = 0f, s1 = total;
            if (a.Snapped)
                TrailRules.DistanceToSpine(s, a.Pos, out s0, out _);
            if (b.Snapped)
                TrailRules.DistanceToSpine(s, b.Pos, out s1, out _);
            if (!(s1 - s0 > 0.5f))
                return null;
            var wid = new List<float>(s.Width);
            var pts = new List<float2> { a.Snapped ? a.Pos : s.Pos[0] };
            var hw = new List<float> { 0.5f * WidthAt(arc, wid, s0) };
            for (int k = 1; k < s.Count - 1; k++)
            {
                if (arc[k] <= s0 + 0.5f || arc[k] >= s1 - 0.5f)
                    continue;
                pts.Add(s.Pos[k]);
                hw.Add(0.5f * s.Width[k]);
            }
            pts.Add(b.Snapped ? b.Pos : s.Pos[s.Count - 1]);
            hw.Add(0.5f * WidthAt(arc, wid, s1));
            float[] h = hw.ToArray();
            return ShapeOf(pts.ToArray(), h, h, 0f, 0f);
        }

        private static float WidthAt(float[] arc, List<float> wid, float d)
        {
            int k = TrailRules.SegmentAt(arc, d);
            float seg = arc[k + 1] - arc[k];
            float f = seg > 1e-6f ? math.saturate((d - arc[k]) / seg) : 0f;
            return math.lerp(wid[k], wid[k + 1], f);
        }
    }
}
