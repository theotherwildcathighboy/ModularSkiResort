// PB-base / PB-summit / PB-peak / PB-low (T353a, docs research 1.1 T353-DESIGN sections 1.3 and 4.2): the base area, the summit label above its
// peak, the secondary peaks and the lowest-point mark.
// Part 1, the tables (the pure rules of TrailMapRules): BaseArea (no lift, one lift, two clusters, a tie goes to the lower cluster, the
// Welcome Sign and the road lodges tip a close score), ShowLowMark (100 ft = 30.48 m), SecondaryPeaks (clusters at 300 m, 400 m from the
// summit, 0.6 of the vertical, at most two, highest first).
// Part 2, the scene: AreaPoints.Of builds the hub's points for a scene the way SkiResortHubUISystem.TrailMap.cs does (summit = the highest
// trail point, base = TrailMapRules.BaseArea over the lift bottoms and the lodges, the lowest trail point, the peaks from the lift tops);
// the poster path paints with them (AreaGiven). The spots must sit where the points are (PB-base: the Base spot lies in the winning
// cluster), and at poster, screen and panel sizes the summit label's box lies above its point with its center within 0.5 w
// horizontally (PB-summit), a secondary peak reads as its height alone (PB-peak: its string carries no word), and no elevation label covers
// another trail's line (PT-18 for spots).

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    /// <summary>The hub's area points of a scene (TrailMapState's summit, base area, lowest point, peaks) in the overlay's float4 form.</summary>
    internal struct AreaPoints
    {
        public float4 Summit, Base, Low, PeakA, PeakB;
        public int BaseAnchor;
        public List<int> Members;
        public float2[] Bottoms;

        public static AreaPoints Of(Scene scene)
        {
            Field f = Field.Of(scene.Main, scene.Back);
            var r = new AreaPoints { Members = new List<int>(), BaseAnchor = -1 };
            float hi = float.NegativeInfinity, lo = float.PositiveInfinity;
            float2 hiAt = default, loAt = default;
            foreach (TrailIn t in scene.Trails)
            {
                if (t.Kind == PanoramaRules.SwathCatTrack)
                    continue;
                foreach (float2 p in t.Pts)
                {
                    float h = f.Height(p.x, p.y);
                    if (h > hi) { hi = h; hiAt = p; }
                    if (h < lo) { lo = h; loAt = p; }
                }
            }
            if (float.IsNegativeInfinity(hi))
                return r;
            r.Summit = new float4(hiAt, hi, 1f);
            var bottoms = new List<float2>();
            var bottomM = new List<float>();
            var tops = new List<float2>();
            var topM = new List<float>();
            foreach (LiftIn l in scene.Lifts)
            {
                bottoms.Add(l.Base);
                bottomM.Add(f.Height(l.Base.x, l.Base.y));
                tops.Add(l.Top);
                topM.Add(f.Height(l.Top.x, l.Top.y));
            }
            var lodges = new List<float2>();
            foreach (BuildingIn b in scene.Buildings)
                if (b.Kind == "lodge")
                    lodges.Add(new float2(b.X, b.Z));
            r.Bottoms = bottoms.ToArray();
            float baseM = lo;
            float2 baseAt = loAt;
            if (bottoms.Count > 0)
            {
                r.BaseAnchor = TrailMapRules.BaseArea(bottoms, bottomM, lodges, false, float2.zero, r.Members, out _);
                if (r.BaseAnchor >= 0)
                {
                    baseM = bottomM[r.BaseAnchor];
                    baseAt = bottoms[r.BaseAnchor];
                }
            }
            r.Base = new float4(baseAt, baseM, 1f);
            if (TrailMapRules.ShowLowMark(lo, baseM))
                r.Low = new float4(loAt, lo, 1f);
            var keep = new List<int>();
            TrailMapRules.SecondaryPeaks(tops, topM, hiAt, hi, baseM, keep);
            if (keep.Count > 0) r.PeakA = new float4(tops[keep[0]], topM[keep[0]], 1f);
            if (keep.Count > 1) r.PeakB = new float4(tops[keep[1]], topM[keep[1]], 1f);
            return r;
        }
    }

    internal static class BaseGate
    {
        /// <summary>Part 1: the pure rules as tables.</summary>
        public static void Tables(Action<bool, string, string> check)
        {
            var members = new List<int>();
            var none = new List<float2>();
            // no lift: no base area
            int a0 = TrailMapRules.BaseArea(new List<float2>(), new List<float>(), none, false, float2.zero, members, out _);
            check(a0 == -1 && members.Count == 0, "PB-base", "no lift: no base area (the caller falls back to the lowest trail point)");
            // one lift: its bottom
            int a1 = TrailMapRules.BaseArea(new List<float2> { new float2(10f, 10f) }, new List<float> { 540f }, none, false, float2.zero, members, out int s1);
            check(a1 == 0 && members.Count == 1 && s1 == 2, "PB-base", $"one lift: its bottom (index {a1}, score {s1})");
            // Corwen's shape: four bottoms within 250 m of each other (single linkage), one alone 1.2 km away and lower
            var bot = new List<float2> { new float2(0f, 0f), new float2(80f, 0f), new float2(270f, 0f), new float2(160f, 150f), new float2(-1200f, 0f) };
            var bm = new List<float> { 545.8f, 542.1f, 536.8f, 547.8f, 534.1f };
            int a2 = TrailMapRules.BaseArea(bot, bm, none, false, float2.zero, members, out int s2);
            check(a2 == 2 && members.Count == 4 && !members.Contains(4) && s2 == 8, "PB-base",
                $"a cluster of four bottoms beats the lone lower one: the anchor is the cluster's lowest bottom (index {a2}, members {members.Count}, score {s2})");
            // two clusters tied: the lower one
            var two = new List<float2> { new float2(0f, 0f), new float2(100f, 0f), new float2(2000f, 0f), new float2(2100f, 0f) };
            var twoM = new List<float> { 600f, 610f, 540f, 560f };
            int a3 = TrailMapRules.BaseArea(two, twoM, none, false, float2.zero, members, out _);
            check(a3 == 2 && members.Count == 2 && members.Contains(3), "PB-base", $"two clusters tied: the lower one wins (anchor {a3})");
            // the Welcome Sign breaks the tie
            int a4 = TrailMapRules.BaseArea(two, twoM, none, true, new float2(60f, 40f), members, out int s4);
            check(a4 == 0 && s4 == 5, "PB-base", $"the Welcome Sign within 250 m of a cluster adds 1 and wins the tie (anchor {a4}, score {s4})");
            // a road lodge counts too; a lodge 400 m from every bottom does not
            int a5 = TrailMapRules.BaseArea(two, twoM, new List<float2> { new float2(2050f, 30f), new float2(2500f, 0f) }, false, float2.zero, members, out int s5);
            check(a5 == 2 && s5 == 5, "PB-base", $"a road lodge near a cluster adds 1, one 400 m away adds none (score {s5})");
            // the anchor lies in the winning cluster
            check(members.Contains(a5), "PB-base", "the base area's anchor is a member of the winning cluster");

            check(TrailMapRules.ShowLowMark(500f, 530.48f) && !TrailMapRules.ShowLowMark(501f, 530.48f) && TrailMapRules.ShowLowMark(0f, 31f)
                  && !TrailMapRules.ShowLowMark(float.NaN, 500f) && !TrailMapRules.ShowLowMark(500f, 480f), "PB-low",
                $"the lowest trail point's quiet height shows only 30.48 m (100 ft) or more below the base: 30 m no, 30.48 m yes; Corwen's 3-12 m shows none");

            // peaks: summit at the origin, base 540, summit 900 (vertical 360, a peak needs 540 + 216 = 756 m and 400 m of distance)
            var pk = new List<int>();
            var tops = new List<float2> { new float2(50f, 0f), new float2(900f, 0f), new float2(950f, 100f), new float2(0f, 1500f), new float2(-1500f, 0f), new float2(0f, -1500f) };
            var topM = new List<float> { 898f, 876f, 870f, 800f, 700f, 780f };
            TrailMapRules.SecondaryPeaks(tops, topM, new float2(0f, 0f), 900f, 540f, pk);
            check(pk.Count == 2 && pk[0] == 1 && pk[1] == 3, "PB-peak", $"peaks: the summit's own top (50 m away), a lower cluster member and a top under 0.6 of the vertical are left out; the two highest remain ({string.Join(",", pk)})");
            TrailMapRules.SecondaryPeaks(tops, topM, new float2(0f, 0f), 900f, 540f, pk);
            check(pk.Count <= TrailMapRules.PeakMax, "PB-peak", $"at most {TrailMapRules.PeakMax} peaks");
            TrailMapRules.SecondaryPeaks(tops, topM, new float2(float.NaN), 900f, 540f, pk);
            check(pk.Count == 0, "PB-peak", "no summit point: no peaks");
        }

        /// <summary>Part 2 on one render (poster, screen or panel size): where the labels and the spots are.</summary>
        public static void Labels(Scene scene, AreaPoints ap, string tag, string size, Poster.Result r, Action<bool, string, string> check, Action<string> info)
        {
            const int S = PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride;
            bool sumSeen = false, sumOk = true, onTrail = false;
            string why = "";
            var segs = Poster.TrailSegments(r.Lines, r.W, r.PaintH);
            int peaksLabeled = 0;
            for (int k = 0; k + S - 1 < r.Placements.Count; k += S)
            {
                if ((int)r.Placements.Get(k) != PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.KindSpot)
                    continue;
                int code = (int)r.Placements.Get(k + 1), kind = code >> 4;
                float cx = r.Placements.Get(k + 2), cy = r.Placements.Get(k + 3), w = r.Placements.Get(k + 4), h = r.Placements.Get(k + 5);
                // the point of this kind (the visible spot of the kind; peaks: the nearest of the kind)
                float2 best = default;
                float bd = float.MaxValue;
                for (int i = 0; i + 4 < r.Spots.Count; i += 5)
                    if ((int)r.Spots.Get(i) == kind && r.Spots.Get(i + 4) > 0.5f)
                    {
                        float2 p = new float2(r.Spots.Get(i + 1) * r.W / TrailMapRules.MapUnits, r.Spots.Get(i + 2) * r.PaintH / TrailMapRules.MapUnits);
                        float d = math.distance(p, new float2(cx, cy));
                        if (d < bd) { bd = d; best = p; }
                    }
                if (bd == float.MaxValue)
                    continue;
                if (kind == PanoramaPasses.SpotSummit)
                {
                    sumSeen = true;
                    bool above = cy + h * 0.5f <= best.y + 0.5f, centered = math.abs(cx - best.x) <= 0.5f * w + 0.5f;
                    if (!(above && centered))
                    {
                        sumOk = false;
                        why += $" summit box center {cx:F0},{cy:F0} {w:F0}x{h:F0} vs point {best.x:F0},{best.y:F0}";
                    }
                }
                if (kind == PanoramaPasses.SpotPeak)
                    peaksLabeled++;
                // PT-18 for the elevations: no other trail's painted line crosses the label's box
                foreach (var sg in segs)
                    if (PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.SegmentInBox(sg.Seg.xy - new float2(cx, cy), sg.Seg.zw - new float2(cx, cy), w * 0.5f, h * 0.5f))
                    {
                        onTrail = true;
                        why += $" kind {kind} label at {cx:F0},{cy:F0} covers trail #{sg.Index}";
                        break;
                    }
            }
            if (ap.Summit.w > 0f && r.Spots.Count > 0)
            {
                bool anyVisible = false;
                for (int i = 0; i + 4 < r.Spots.Count; i += 5)
                    if ((int)r.Spots.Get(i) == PanoramaPasses.SpotSummit && r.Spots.Get(i + 4) > 0.5f)
                        anyVisible = true;
                if (anyVisible)
                    check(sumSeen && sumOk, "PB-summit", $"{tag} {size}: the summit label's box lies above its point, its center within 0.5 w ({(sumSeen ? "placed" : "NOT placed")}{why})");
            }
            check(!onTrail, "PT-18", $"{tag} {size}: no elevation label's box covers another trail's painted line{(onTrail ? ":" + why : "")}");
            int peaksVisible = 0;
            for (int i = 0; i + 4 < r.Spots.Count; i += 5)
                if ((int)r.Spots.Get(i) == PanoramaPasses.SpotPeak && r.Spots.Get(i + 4) > 0.5f)
                    peaksVisible++;
            check(peaksLabeled == peaksVisible, "PB-peak", $"{tag} {size}: every visible secondary peak carries its height alone, no word ({peaksLabeled} of {peaksVisible})");
        }

        /// <summary>Part 2 on the scene: the points and the base area.</summary>
        public static void SceneChecks(Scene scene, string tag, Action<bool, string, string> check, Action<string> info)
        {
            AreaPoints ap = AreaPoints.Of(scene);
            if (ap.Summit.w <= 0f)
                return;
            check(ap.BaseAnchor < 0 || ap.Members.Contains(ap.BaseAnchor), "PB-base", $"{tag}: the Base spot lies in the winning cluster ({ap.Members.Count} lift bottoms, anchor {ap.BaseAnchor})");
            info($"PB-base {tag}: summit {ap.Summit.z:F1} m, base {ap.Base.z:F1} m at lift bottom #{ap.BaseAnchor} (cluster of {ap.Members.Count}), lowest trail point mark {(ap.Low.w > 0f ? ap.Low.z.ToString("F1") + " m" : "none")}, " +
                 $"peaks {(ap.PeakA.w > 0f ? ap.PeakA.z.ToString("F1") : "-")} {(ap.PeakB.w > 0f ? ap.PeakB.z.ToString("F1") : "-")}");
        }
    }
}
