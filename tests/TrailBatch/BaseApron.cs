// The base apron (BaseApronRules): an unjoined trail end near a lift station runs out to the station as a flat groomed ribbon.
//   TB-BA1  the station pick: the nearest within the reach, ahead of the end; one inside the ring whatever its angle; none past the reach
//   TB-BA2  the ends: the downhill end runs out to a base station, the uphill one to a top station
//   TB-BA3  the shape: it starts under the trail (inside its walls), ends past the station's center, flares to the ring plus WrapM
//   TB-BA4  the gap: before, the ground between the trail's end and the station's ring is bare; after, the runout covers it
//   TB-BA5  the ring: nothing draws inside the station's keep-clear circle; the runout wraps the station's sides
//   TB-BA6  two trails from two sides: their runouts meet in front of the station (one groomed area)
//   TB-BA7  the flat top: under every trail's interior lift (a trail draws over its runout), over the outline's edge lift
//   TB-BA8  no fold: a sharp turn to the station keeps every top triangle the same way up (ClampToBends)
//   TB-BA9  the clip: a building across the way cuts the spine before it; a road beside it is a hole; a tree is a hole, never a cut;
//           an obstacle at the trail's end drops the runout; the station's own lot is no obstacle
//   TB-BA10 the top: the uphill end of a trail runs out to an unload station the same way
//   TB-BA11 the look: the runout draws the trail's end segment, groomed, and dissolves with the trail (the shown share)
//   TB-BA12 an icy trail beside a dry one: their runouts cut through each other on rough ground, so the runout never draws ice
//   TB-GP1  a gun makes snow only for the trail it stands beside (TrailSnowRules.GunSegment: half width + GunReachM)
//   TB-SN1  slow, merge and caution signs stand only while the area is in season; trailheads, park gates and plain signs all year
// With TB_PREVIEW_DIR set, it writes the base area before and after (plan view: trails gray-white, runouts white, the station red).

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private const float BaRing = 14f;

        private static void BaseApronTests()
        {
            BaPick();
            BaEnds();
            BaShape();
            BaGapAndRing();
            BaFlatTop();
            BaFold();
            BaClip();
            BaTop();
            BaLook();
            BaIce();
            BaPreviews();
            GunReach();
            SeasonalSigns();
        }

        private static RibbonSegment BaSeg(float depth = 1f, bool groomed = true) => new RibbonSegment { DepthM = depth, Groomed = groomed };

        /// <summary>The base scene: a station at the origin, trail A straight down to 70 m above it, trail B from the upper left to
        /// 65 m from it.</summary>
        private static void BaScene(out TrailShape a, out TrailShape b, out float2 station)
        {
            station = float2.zero;
            a = TrailRules.Line(new float2(0f, 260f), new float2(0f, 70f), 30f);
            b = TrailRules.Line(new float2(-210f, 170f), new float2(-50f, 42f), 24f);
        }

        private static RibbonPlan BaLayTrail(TrailShape s, uint seed, float3[] keep = null) =>
            TrailRibbonRules.Lay(s, _ => BaSeg(), keep, seed);

        private static RibbonPlan BaLayApron(TrailShape trail, int end, float2 station, uint seed, ApronClip clip = null, float show = 1f,
                                             RibbonSegment? seg = null)
        {
            TrailShape r = BaseApronRules.Plan(trail, end, station, BaRing, clip, out _, out bool cut);
            if (r == null)
                return null;
            RibbonSegment s = BaseApronRules.SegmentOf(seg ?? BaSeg());
            var keep = new[] { new float3(station, BaRing) };
            return TrailRibbonRules.Lay(r, _ => s, keep, seed, true, default(SlideLook), BaseApronRules.StartEnd(), BaseApronRules.FarEnd(cut), show, 0f,
                BaseApronRules.FlatLiftM, clip != null ? (Func<float2, float>)clip.Distance : null);
        }

        /// <summary>Whether <paramref name="q"/> lies in a top triangle of any of the plans.</summary>
        private static bool BaCovered(float2 q, params RibbonPlan[] plans)
        {
            foreach (RibbonPlan p in plans)
            {
                if (p == null || p.Tri == null)
                    continue;
                foreach (int[] t in p.Tri)
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        if (!IsTop(p, t, i))
                            continue;
                        float2 a = p.Xz[t[i]], b = p.Xz[t[i + 1]], c = p.Xz[t[i + 2]];
                        float area = Cross2(b - a, c - a);
                        if (math.abs(area) < 1e-9f)
                            continue;
                        float w0 = Cross2(c - b, q - b) / area, w1 = Cross2(a - c, q - c) / area, w2 = 1f - w0 - w1;
                        if (w0 >= 0f && w1 >= 0f && w2 >= 0f)
                            return true;
                    }
            }
            return false;
        }

        /// <summary>The drawn area of a plan (its top triangles, m2); 0 for none.</summary>
        private static float BaArea(RibbonPlan p)
        {
            float area = 0f;
            if (p == null || p.Tri == null)
                return 0f;
            foreach (int[] t in p.Tri)
                for (int i = 0; i < t.Length; i += 3)
                    if (IsTop(p, t, i))
                        area += 0.5f * math.abs(Cross2(p.Xz[t[i + 1]] - p.Xz[t[i]], p.Xz[t[i + 2]] - p.Xz[t[i]]));
            return area;
        }

        /// <summary>The share of <paramref name="n"/> points on a - b that the plans cover.</summary>
        private static float BaShare(float2 a, float2 b, int n, params RibbonPlan[] plans)
        {
            int hit = 0;
            for (int i = 0; i < n; i++)
                if (BaCovered(math.lerp(a, b, (i + 0.5f) / n), plans))
                    hit++;
            return hit / (float)n;
        }

        // TB-BA1
        private static void BaPick()
        {
            var st = new List<float2> { new float2(0f, -60f), new float2(30f, -20f), new float2(0f, -200f), new float2(0f, 30f) };
            float2 end = float2.zero, down = new float2(0f, -1f);
            int near = BaseApronRules.PickStation(end, down, st, BaseApronRules.BaseReachM, BaRing);
            // (30, -20) is 36 m away but 56 deg off the direction: it is the nearest ahead within the reach; (0, 30) lies behind
            int behind = BaseApronRules.PickStation(end, down, new List<float2> { new float2(0f, 30f) }, BaseApronRules.BaseReachM, BaRing);
            int ring = BaseApronRules.PickStation(end, down, new List<float2> { new float2(0f, 10f) }, BaseApronRules.BaseReachM, BaRing);
            int far = BaseApronRules.PickStation(end, down, new List<float2> { new float2(0f, -95f) }, BaseApronRules.BaseReachM, BaRing);
            int side = BaseApronRules.PickStation(end, down, new List<float2> { new float2(60f, -5f) }, BaseApronRules.BaseReachM, BaRing);
            Check(near == 1 && behind == -1 && ring == 0 && far == -1 && side == -1, "TB-BA1",
                $"the pick: nearest ahead {near} (want 1), behind {behind} (want -1), inside the ring {ring} (want 0), past the reach {far} " +
                $"(want -1), 85 deg to the side {side} (want -1)");
        }

        // TB-BA2
        private static void BaEnds()
        {
            BaseApronRules.Ends(100f, 40f, out int b0, out int t0);
            BaseApronRules.Ends(40f, 100f, out int b1, out int t1);
            Check(b0 == 1 && t0 == 0 && b1 == 0 && t1 == 1, "TB-BA2",
                $"the ends: drawn downhill the last point runs out to a base station ({b0}/{t0}), drawn uphill the first ({b1}/{t1})");
        }

        // TB-BA3
        private static void BaShape()
        {
            BaScene(out TrailShape a, out _, out float2 st);
            TrailShape r = BaseApronRules.Runout(a, 1, st, BaRing, out float under);
            float[] arcA = TrailRules.Arc(a.Pos);
            float dStart = TrailRules.DistanceToSpine(a, r.Pos[0], out float atStart, out _);
            float2 last = r.Pos[r.Count - 1];
            float underMax = 0f;
            float[] arcR = TrailRules.Arc(r.Pos);
            for (int i = 0; i < r.Count && arcR[i] <= under + 1e-3f; i++)
                underMax = math.max(underMax, r.Width[i]);
            float wEnd = r.Width[r.Count - 1];
            Check(r != null && dStart < 0.5f && math.abs(atStart - (arcA[arcA.Length - 1] - under)) < 1f && underMax <= 30f - 2f * BaseApronRules.UnderInsetM + 1e-3f,
                "TB-BA3a", $"the runout starts {under:F1} m back under the trail (at arc {atStart:F1} of {arcA[arcA.Length - 1]:F1}, {dStart:F2} m off " +
                           $"its spine) and stays {BaseApronRules.UnderInsetM} m inside its walls there (widest {underMax:F1} m of 30)");
            Check(math.abs(last.y - (-BaseApronRules.TipPastM)) < 0.5f && math.abs(last.x) < 0.5f && math.abs(wEnd - 2f * (BaRing + BaseApronRules.WrapM)) < 0.01f,
                "TB-BA3b", $"it ends {-last.y:F1} m past the station's center (want {BaseApronRules.TipPastM}) at {wEnd:F1} m wide (the ring + " +
                           $"{BaseApronRules.WrapM} m each side)");
        }

        // TB-BA4, TB-BA5, TB-BA6
        private static void BaGapAndRing()
        {
            BaScene(out TrailShape a, out TrailShape b, out float2 st);
            var keep = new[] { new float3(st, BaRing) };
            RibbonPlan pa = BaLayTrail(a, 11u, keep), pb = BaLayTrail(b, 23u, keep);
            RibbonPlan ra = BaLayApron(a, 1, st, BaseApronRules.SeedOf(11, 1)), rb = BaLayApron(b, 1, st, BaseApronRules.SeedOf(23, 1));
            // the gap: from 6 m before trail A's end to the ring, on the line to the station
            float2 g0 = new float2(0f, 76f), g1 = new float2(0f, BaRing + 1f);
            float before = BaShare(g0, g1, 60, pa, pb), after = BaShare(g0, g1, 60, pa, pb, ra, rb);
            float2 h0 = b.Pos[b.Count - 1], h1 = st + math.normalize(h0 - st) * (BaRing + 1f);
            float beforeB = BaShare(h0, h1, 60, pa, pb), afterB = BaShare(h0, h1, 60, pa, pb, ra, rb);
            Check(before < 0.2f && beforeB < 0.2f, "TB-BA4a", $"before: the ground between the trail ends and the station is bare ({before:P0} and {beforeB:P0} covered)");
            Check(after >= 0.95f && afterB >= 0.95f, "TB-BA4b", $"after: the runouts cover it ({after:P0} and {afterB:P0})");
            int inside = 0;
            foreach (RibbonPlan p in new[] { ra, rb })
                foreach (int[] t in p.Tri)
                    for (int i = 0; i < t.Length; i += 3)
                        if (IsTop(p, t, i) && math.distance((p.Xz[t[i]] + p.Xz[t[i + 1]] + p.Xz[t[i + 2]]) / 3f, st) < BaRing - 0.3f)
                            inside++;
            Check(inside == 0, "TB-BA5a", $"nothing draws inside the station's {BaRing} m ring ({inside} top triangle(s) there)");
            // the sides of the station: the points 4 m outside the ring, square to trail A's line (x = +-18 at the station's row)
            bool wrapA = BaCovered(new float2(BaRing + 4f, 0f), ra) && BaCovered(new float2(-BaRing - 4f, 0f), ra);
            Check(wrapA, "TB-BA5b", "the runout wraps the station: the points 4 m outside its ring on both sides are groomed");
            // the arc in front of the station (from trail B's side to trail A's) at the ring + 3 m: one groomed area
            int hit = 0, n = 0;
            float angB = math.atan2(h0.y - st.y, h0.x - st.x), angA = math.PI / 2f;
            for (float t = 0f; t <= 1.0001f; t += 0.05f, n++)
            {
                float ang = math.lerp(angB, angA, t);
                if (BaCovered(st + new float2(math.cos(ang), math.sin(ang)) * (BaRing + 3f), pa, pb, ra, rb))
                    hit++;
            }
            Check(hit == n, "TB-BA6", $"the two runouts meet in front of the station: {hit} of {n} points on the arc between them are groomed");
        }

        // TB-BA7
        private static void BaFlatTop()
        {
            BaScene(out TrailShape a, out _, out float2 st);
            RibbonPlan r = BaLayApron(a, 1, st, BaseApronRules.SeedOf(11, 1), null, 1f, BaSeg(2f));
            float most = 0f;
            for (int i = 0; i < r.GridVertices; i++)
                most = math.max(most, r.Lift[i]);
            float trailMin = TrailRibbonRules.BaseLiftM;   // a trail's interior on no depth and no bias
            Check(most <= BaseApronRules.FlatLiftM + TrailRibbonRules.OverlapBiasM + 1e-4f && most < trailMin && BaseApronRules.FlatLiftM > TrailRibbonRules.EdgeLiftM,
                "TB-BA7", $"the runout's top is flat at most {most:F3} m on 2 m of snow (a trail's interior is {trailMin:F2} m and up, its edge " +
                          $"{TrailRibbonRules.EdgeLiftM:F2} m): the trail draws over it");
        }

        // TB-BA8
        private static void BaFold()
        {
            // a trail ending at 60 m from the station with the station 75 deg off its direction: a sharp turn
            TrailShape t = TrailRules.Line(new float2(0f, 200f), new float2(0f, 60f), 40f);
            float2 st = new float2(58f, 44f);
            int worst = 0, plans = 0;
            foreach (float2 s in new[] { st, new float2(-58f, 44f), new float2(20f, 10f) })
            {
                RibbonPlan r = BaLayApron(t, 1, s, 7u);
                if (r == null)
                    continue;
                plans++;
                int pos = 0, neg = 0;
                foreach (int[] tri in r.Tri)
                    for (int i = 0; i < tri.Length; i += 3)
                    {
                        if (!IsTop(r, tri, i))
                            continue;
                        float c = Cross2(r.Xz[tri[i + 1]] - r.Xz[tri[i]], r.Xz[tri[i + 2]] - r.Xz[tri[i]]);
                        if (c > 1e-6f) pos++;
                        else if (c < -1e-6f) neg++;
                    }
                worst = math.max(worst, math.min(pos, neg));
            }
            Check(plans == 3 && worst == 0, "TB-BA8", $"a sharp turn to the station folds no row: {worst} top triangle(s) the other way up over {plans} runout(s)");
        }

        // TB-BA9
        private static void BaClip()
        {
            BaScene(out TrailShape a, out _, out float2 st);
            // a lodge across the way, 40 m above the station
            var lodge = new ApronClip();
            lodge.AddBox(new float2(0f, 40f), new float2(1f, 0f), new float2(15f, 6f), BaseApronRules.BuildingMarginM, true);
            TrailShape cutShape = BaseApronRules.Plan(a, 1, st, BaRing, lodge, out float under, out bool cut);
            RibbonPlan rc = BaLayApron(a, 1, st, 3u, lodge);
            float2 lastC = cutShape.Pos[cutShape.Count - 1];
            int inLodge = 0;
            foreach (int[] t in rc.Tri)
                for (int i = 0; i < t.Length; i += 3)
                    if (IsTop(rc, t, i) && lodge.Distance((rc.Xz[t[i]] + rc.Xz[t[i + 1]] + rc.Xz[t[i + 2]]) / 3f) < -0.2f)
                        inLodge++;
            Check(cut && lastC.y >= 46.5f - 0.01f && lastC.y <= 48f && inLodge == 0, "TB-BA9a",
                $"a building across the way cuts the spine at it (ends at {lastC.y:F1} m, the lot's edge at 46.5 m) and nothing draws on its lot ({inLodge})");
            Check(BaCovered(new float2(0f, 48.6f), rc) && BaCovered(new float2(12f, 48.6f), rc), "TB-BA9b",
                "the runout runs up to the lodge's lot edge, square (groomed 2 m before it, on the axis and 12 m aside)");
            // a road beside the way (x = 20..30): a hole, no cut
            var road = new ApronClip();
            road.AddStrip(new float2(25f, 80f), new float2(25f, -40f), 4f + BaseApronRules.RoadMarginM, true);
            BaseApronRules.Plan(a, 1, st, BaRing, road, out _, out bool roadCut);
            RibbonPlan rr = BaLayApron(a, 1, st, 3u, road);
            int onRoad = 0;
            foreach (int[] t in rr.Tri)
                for (int i = 0; i < t.Length; i += 3)
                    if (IsTop(rr, t, i) && road.Distance((rr.Xz[t[i]] + rr.Xz[t[i + 1]] + rr.Xz[t[i + 2]]) / 3f) < -0.2f)
                        onRoad++;
            Check(!roadCut && onRoad == 0 && BaCovered(new float2(0f, 30f), rr), "TB-BA9c",
                $"a road beside the runout: no cut ({roadCut}), nothing draws on it ({onRoad}), the way to the station stays groomed");
            // a tree on the spine: a hole, never a cut
            var tree = new ApronClip();
            tree.AddCircle(new float2(0f, 40f), BaseApronRules.TreeClearM, false);
            BaseApronRules.Plan(a, 1, st, BaRing, tree, out _, out bool treeCut);
            RibbonPlan rt = BaLayApron(a, 1, st, 3u, tree);
            Check(!treeCut && !BaCovered(new float2(0f, 40f), rt) && BaCovered(new float2(0f, 30f), rt), "TB-BA9d",
                "a tree on the way is a well in the runout, not its end");
            // water right at the trail's end: no runout
            var pond = new ApronClip();
            pond.AddCircle(new float2(0f, 66f), BaseApronRules.WaterRadiusM, true);
            TrailShape none = BaseApronRules.Plan(a, 1, st, BaRing, pond, out _, out bool pondCut);
            Check(pondCut && none == null, "TB-BA9e", $"water {BaseApronRules.MinRunM} m or less past the trail's end drops the runout");
            // the station's own lot (a box that holds the station) is no obstacle; a lodge beside it is
            var stations = new List<float2> { st };
            bool own = ApronClip.HoldsAny(new float2(4f, -6f), new float2(0.7f, 0.7f), new float2(12f, 20f), stations);
            bool lodgeHolds = ApronClip.HoldsAny(new float2(0f, 40f), new float2(1f, 0f), new float2(15f, 6f), stations);
            Check(own && !lodgeHolds, "TB-BA9f", $"a rotated lot around the station holds it ({own}), the lodge's lot does not ({lodgeHolds})");
        }

        // TB-BA10
        private static void BaTop()
        {
            // a trail drawn downhill from 30 m below an unload station at (0, 300)
            TrailShape t = TrailRules.Line(new float2(0f, 270f), new float2(0f, 60f), 30f);
            float2 unload = new float2(0f, 300f);
            float2 outward = -TrailRibbonRules.EndDirection(t, 0);
            int pick = BaseApronRules.PickStation(t.Pos[0], outward, new List<float2> { unload }, BaseApronRules.TopReachM, BaRing);
            RibbonPlan pt = BaLayTrail(t, 5u, new[] { new float3(unload, BaRing) });
            RibbonPlan rt = BaLayApron(t, 0, unload, 9u);
            float before = BaShare(new float2(0f, 266f), new float2(0f, 300f - BaRing - 1f), 30, pt);
            float after = BaShare(new float2(0f, 266f), new float2(0f, 300f - BaRing - 1f), 30, pt, rt);
            Check(pick == 0 && before < 0.3f && after >= 0.95f, "TB-BA10",
                $"the top: the uphill end runs out to the unload station ({pick}): {before:P0} covered before, {after:P0} after");
        }

        // TB-BA11
        private static void BaLook()
        {
            RibbonSegment natural = new RibbonSegment { DepthM = 0.8f, Groomed = false, Wear = 0.3f, Icy = true };
            RibbonSegment s = BaseApronRules.SegmentOf(natural);
            BaScene(out TrailShape a, out _, out float2 st);
            RibbonPlan shown = BaLayApron(a, 1, st, 3u, null, 1f), gone = BaLayApron(a, 1, st, 3u, null, 0f), half = BaLayApron(a, 1, st, 3u, null, 0.5f);
            float tShown = BaArea(shown), tGone = BaArea(gone), tHalf = BaArea(half);
            Check(s.Groomed && s.DepthM == 0.8f && s.Wear == 0.3f && !s.Icy, "TB-BA11a",
                "the runout draws the trail's end segment (depth, wear), groomed and without its ice");
            Check(tGone == 0 && tHalf > 0 && tHalf < tShown, "TB-BA11b",
                $"it dissolves with its trail: {tShown:F0} m2 drawn shown, {tHalf:F0} m2 at half, {tGone:F0} m2 hidden");
        }

        /// <summary>The surface and the height of a draped plan at <paramref name="q"/> (its top triangles); false outside it.</summary>
        private static bool BaAt(RibbonPlan p, float[] y, float2 q, out int surface, out float height)
        {
            for (surface = 0; surface < p.Tri.Length; surface++)
            {
                int[] t = p.Tri[surface];
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (!IsTop(p, t, i))
                        continue;
                    float2 a = p.Xz[t[i]], b = p.Xz[t[i + 1]], c = p.Xz[t[i + 2]];
                    float area = Cross2(b - a, c - a);
                    if (math.abs(area) < 1e-9f)
                        continue;
                    float w0 = Cross2(c - b, q - b) / area, w1 = Cross2(a - c, q - c) / area, w2 = 1f - w0 - w1;
                    if (w0 < 0f || w1 < 0f || w2 < 0f)
                        continue;
                    height = w0 * y[t[i]] + w1 * y[t[i + 1]] + w2 * y[t[i + 2]];
                    return true;
                }
            }
            height = 0f;
            return false;
        }

        /// <summary>The heights of a plan draped as in the game: the ground, the lift and the sag raise.</summary>
        private static float[] BaDrape(RibbonPlan p, HostTerrain ground)
        {
            var y = new float[p.Xz.Length];
            for (int i = 0; i < y.Length; i++)
                y[i] = ground.Sample(p.Xz[i]) + p.Lift[i];
            var h = new HostHeight { T = ground };
            float[] raise = TrailRibbonRules.SagRaise(p, TrailRibbonRules.TopTriangles(p), y, ref h);
            for (int i = 0; i < y.Length; i++)
                y[i] += raise[i];
            return y;
        }

        // TB-BA12
        private static void BaIce()
        {
            // the base scene on a rough mountainside (the host terrain starts at 0, 0)
            BaScene(out TrailShape a, out TrailShape b, out float2 st);
            var shift = new float2(280f, 280f);
            for (int i = 0; i < a.Count; i++) a.Pos[i] += shift;
            for (int i = 0; i < b.Count; i++) b.Pos[i] += shift;
            st += shift;
            HostTerrain ground = HostTerrain.Rough(160, new float2(0f, 0.12f), 0.5f, 7u);
            RibbonSegment icy = BaSeg(2.2f), dry = BaSeg(2.2f);
            icy.Icy = true;
            var keep = new[] { new float3(st, BaRing) };
            RibbonPlan Lay(TrailShape trail, uint seed, RibbonSegment s) => TrailRibbonRules.Lay(
                BaseApronRules.Plan(trail, 1, st, BaRing, null, out _, out bool cut), _ => s, keep, seed, true, default(SlideLook), BaseApronRules.StartEnd(),
                BaseApronRules.FarEnd(cut), 1f, 0f, BaseApronRules.FlatLiftM);
            // what the eye sees from above where both runouts lie: ice, and how often each sheet is the upper one
            void Look(RibbonSegment ofA, out int both, out int aOver, out int ice)
            {
                RibbonPlan ra = Lay(a, BaseApronRules.SeedOf(11, 1), ofA), rb = Lay(b, BaseApronRules.SeedOf(23, 1), BaseApronRules.SegmentOf(dry));
                float[] ya = BaDrape(ra, ground), yb = BaDrape(rb, ground);
                both = aOver = ice = 0;
                for (float x = -45f; x <= 45f; x += 1f)
                    for (float z = -45f; z <= 45f; z += 1f)
                    {
                        float2 q = st + new float2(x, z);
                        if (!BaAt(ra, ya, q, out int sa, out float ha) || !BaAt(rb, yb, q, out int sb, out float hb))
                            continue;
                        both++;
                        if (ha > hb)
                            aOver++;
                        if ((ha > hb ? sa : sb) == TrailRibbonRules.SurfaceIcy)
                            ice++;
                    }
            }
            Look(icy, out int both0, out int over0, out int ice0);
            Look(BaseApronRules.SegmentOf(icy), out int both1, out int over1, out int ice1);
            Check(both0 > 300 && over0 > both0 / 10 && over0 < both0 - both0 / 10 && ice0 > both0 / 10, "TB-BA12a",
                $"two runouts of one station on rough ground cut through each other: one is the upper at {over0} of {both0} points, the other at the rest; " +
                $"with the trail's ice {ice0} points show ice (the dark flakes)");
            Check(both1 > 300 && over1 > both1 / 10 && over1 < both1 - both1 / 10 && ice1 == 0, "TB-BA12b",
                $"the runout of an icy trail draws no ice: {ice1} of {both1} points (the sheets still cut, {over1} to {both1 - over1}, in one color)");
        }

        // TB-GP1
        private static void GunReach()
        {
            var m = new TrailSnowModel(11);
            for (int i = 0; i < 11; i++)
            {
                m.Pos[i] = new float2(0f, 5f + 10f * i);   // segment centers every 10 m along a 110 m trail, 30 m wide
                m.WidthM[i] = 30f;
            }
            int wall = TrailSnowRules.GunSegment(m, new float2(16.5f, 52f));      // 1.5 m outside the right wall
            int end = TrailSnowRules.GunSegment(m, new float2(-16.5f, 0.5f));     // at the trail's first corner
            int slack = TrailSnowRules.GunSegment(m, new float2(-24f, 30f));      // 9 m outside the wall
            int far = TrailSnowRules.GunSegment(m, new float2(40f, 50f));         // 25 m outside: another trail's corridor
            int past = TrailSnowRules.GunSegment(m, new float2(0f, 135f));        // 30 m past the last center
            Check(wall == 5 && end == 0 && slack == 2 && far == -1 && past == -1, "TB-GP1",
                $"a gun beside the wall makes snow for its segment ({wall}, want 5), one at the corner for the first ({end}), one 9 m out still " +
                $"({slack}, want 2); one 25 m out ({far}) or 30 m past the last center ({past}) makes none (want -1)");
        }

        // TB-SN1
        private static void SeasonalSigns()
        {
            var seasonal = new[] { SignKind.Slow, SignKind.Merge, SignKind.Caution };
            var allYear = new[] { SignKind.Signpost, SignKind.Board, SignKind.Difficulty, SignKind.Pole, SignKind.Trailhead, SignKind.ParkGate };
            bool ok = true;
            foreach (SignKind k in seasonal)
                ok &= TrailSignRules.IsSeasonal(k) && TrailSignRules.StandsNow(k, true) && !TrailSignRules.StandsNow(k, false);
            foreach (SignKind k in allYear)
                ok &= !TrailSignRules.IsSeasonal(k) && TrailSignRules.StandsNow(k, true) && TrailSignRules.StandsNow(k, false);
            Check(ok && !TrailSignRules.IsSeasonal(SignKind.Closure), "TB-SN1",
                "in July the slow, merge and caution signs are down; the trailheads, park gates and plain signs stand all year (the ropes keep their own layer)");
        }

        private static void BaPreviews()
        {
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            BaScene(out TrailShape a, out TrailShape b, out float2 st);
            var keep = new[] { new float3(st, BaRing) };
            RibbonPlan pa = BaLayTrail(a, 11u, keep), pb = BaLayTrail(b, 23u, keep);
            var lodge = new ApronClip();
            lodge.AddBox(new float2(30f, 22f), new float2(0.94f, 0.34f), new float2(10f, 7f), BaseApronRules.BuildingMarginM, true);
            RibbonPlan ra = BaLayApron(a, 1, st, BaseApronRules.SeedOf(11, 1), lodge), rb = BaLayApron(b, 1, st, BaseApronRules.SeedOf(23, 1), lodge);
            float2 lo = new float2(-170f, -60f), hi = new float2(90f, 180f);
            BaScenePng(Path.Combine(dir, "r127-base-before.png"), lo, hi, st, lodge, new[] { pa, pb }, null);
            BaScenePng(Path.Combine(dir, "r127-base-after.png"), lo, hi, st, lodge, new[] { pa, pb }, new[] { ra, rb });
            Console.WriteLine("INFO  TB-BA base area previews written (before: trails only; after: the runouts, clipped by the lodge lot on the right)");
        }

        /// <summary>Plan view: ground brown, the lodge lot tan, the station ring red, the runouts bright white under the trails (pale
        /// blue-white).</summary>
        private static void BaScenePng(string path, float2 lo, float2 hi, float2 station, ApronClip lodge, RibbonPlan[] trails, RibbonPlan[] aprons)
        {
            const float pxPerM = 3f;
            const int pad = 4;
            int w = (int)math.ceil((hi.x - lo.x) * pxPerM) + 2 * pad, h = (int)math.ceil((hi.y - lo.y) * pxPerM) + 2 * pad;
            var img = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 4;
                    float2 q = lo + new float2(x - pad + 0.5f, h - 1 - y - pad + 0.5f) / pxPerM;
                    float ds = math.distance(q, station);
                    bool lot = lodge != null && lodge.Distance(q) < 0f;
                    byte[] c = ds < BaRing * 0.6f ? new byte[] { 170, 40, 40 } : math.abs(ds - BaRing) < 0.4f ? new byte[] { 200, 60, 60 }
                        : lot ? new byte[] { 150, 130, 100 } : new byte[] { 92, 74, 58 };
                    img[o] = c[0]; img[o + 1] = c[1]; img[o + 2] = c[2]; img[o + 3] = 255;
                }
            if (aprons != null)
                foreach (RibbonPlan p in aprons)
                    if (p != null)
                        RasterTop(p, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
                        {
                            int o = (y * w + x) * 4;
                            img[o] = 250; img[o + 1] = 251; img[o + 2] = 253;
                        });
            foreach (RibbonPlan p in trails)
                RasterTop(p, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
                {
                    int o = (y * w + x) * 4;
                    img[o] = 214; img[o + 1] = 224; img[o + 2] = 238;
                });
            PngTopDown(path, img, w, h);
        }
    }
}
