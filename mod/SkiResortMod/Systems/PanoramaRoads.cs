// PanoramaRoads.cs - the roads of the painted trail map (1.1 T352d, docs research 1.1 T352-DESIGN section 5): which road edges the painting
// keeps, how they join into named roads, how far they fade, the foreground band they open under the base, and the glyph layout of a name
// set along a curve. Pure code over the PanoramaPasses buffer interfaces (Unity.Mathematics only, no allocation, no exceptions), so the
// game's Burst snapshot job (PanoramaSystem.SnapshotJob), the passes (PanoramaPasses) and the host (tests/PanoramaBatch) run the same rules.
// Road records (RoadPts, and the snapshot's candidates): n, width m, kind, name, then n x (x, y, z) world points.
//   kind: KindSmall (a small road near the resort: painted, never named), KindMajor (speed limit RoadMajorMps and up), KindHighway
//   (highway rules), KindAccess (a small road on the shortest net path from the base to the nearest major road: painted and named).
//   name: the index of the road's aggregate in the snapshot's name table (PanoramaSystem.RoadNameOf), -1 = none.
// Selection (SelectRoads): every major road and highway in the snapshot box; every small road edge within NearM of a resort anchor (a lift
// base, a lodge, a school, the welcome sign); the access road (the edge nearest the base anchor, then the cheapest chain of edges that share an
// end point to the first major road). Kept edges of one name and one kind join end to end into one record (one stroke, one label).
// Never saved: nothing here touches save data.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class PanoramaRoads
    {
        /// <summary>Floats before a record's points: n, width, kind, name.</summary>
        public const int Head = 4;
        public const int KindSmall = 0, KindMajor = 1, KindHighway = 2, KindAccess = 3;
        /// <summary>A small road within NearM (m) of a resort anchor is painted.</summary>
        public const float NearM = 250f;
        /// <summary>The access search reads small roads within AccessReachM (m) of the base anchor (the snapshot skips farther ones).</summary>
        public const float AccessReachM = 2500f;
        /// <summary>Two edge ends closer than JoinM (m, plan) share a node (the game's edges end exactly on their node).</summary>
        public const float JoinM = 0.75f;
        /// <summary>The snapshot's candidate list holds at most this many floats (about 1.6 MB of Temp memory in the job).</summary>
        public const int CandMaxFloats = 400000;
        /// <summary>The base anchor is a lodge within BaseLodgeM (m) of the lift bases' center, else the lift base nearest that center.</summary>
        public const float BaseLodgeM = 600f;
        /// <summary>Distance fade (m from the nearest resort anchor): full ink within FadeNearM, gone at FadeFarM.</summary>
        public const float FadeNearM = 700f, FadeFarM = 1700f;
        /// <summary>The foreground band: road points within FrameM (m) of the base anchor may lower the frame's bottom by at most FrameShare
        /// of the content's screen height, so the bottom of the painting shows the valley road and the village. The lowered bottom (the road)
        /// still ends at BottomShareRoads of the height, the same share as without roads: a smaller share zooms the view out further and
        /// lifts the horizon into the sky the title cartouche needs (PT-cart on the fixture fails at 0.91). A road name under the road keeps
        /// off the edge by the placer's edge rule.</summary>
        public const float FrameM = 450f, FrameShare = 0.12f, BottomShareRoads = 0.93f;
        /// <summary>Per edge work floats (SelectRoads): record offset, cost, previous edge, state, kept kind, used.</summary>
        public const int WorkStride = 6;

        public static int Count<TF>(ref TF r, int at) where TF : struct, PanoramaPasses.IFloats => (int)r.Get(at);

        /// <summary>The offset of the record after the one at <paramref name="at"/>.</summary>
        public static int Next<TF>(ref TF r, int at) where TF : struct, PanoramaPasses.IFloats => at + Head + 3 * (int)r.Get(at);

        public static float3 Pt<TF>(ref TF r, int at, int i) where TF : struct, PanoramaPasses.IFloats =>
            new float3(r.Get(at + Head + 3 * i), r.Get(at + Head + 3 * i + 1), r.Get(at + Head + 3 * i + 2));

        public static float2 PlanPt<TF>(ref TF r, int at, int i) where TF : struct, PanoramaPasses.IFloats =>
            new float2(r.Get(at + Head + 3 * i), r.Get(at + Head + 3 * i + 2));

        /// <summary>A road is named on the map: a major road, a highway or the access road, with a name.</summary>
        public static bool Named(int kind, int name) => name >= 0 && kind != KindSmall;

        /// <summary>The overlay index of a named road line (OvLines kind LineRoad): the name and the road kind in one int.</summary>
        public static int LineIndex(int name, int kind) => name * 4 + kind;

        public static int LineName(int index) => index >> 2;

        public static int LineKind(int index) => index & 3;

        /// <summary>The ink's fade at a point <paramref name="distM"/> from the nearest resort anchor (1 near, 0 far).</summary>
        public static float FadeK(float distM) => 1f - math.smoothstep(FadeNearM, FadeFarM, distM);

        // ---- anchors -------------------------------------------------------------------------------------------------------------------

        /// <summary>The resort anchors (x, z pairs into <paramref name="anchors"/>): every lift base and every lodge-kind building.</summary>
        public static void Anchors<TL, TB, TF>(ref TL lifts, ref TB buildings, ref TF anchors)
            where TL : struct, PanoramaPasses.IItems<PanoLift> where TB : struct, PanoramaPasses.IItems<PanoBuilding> where TF : struct, PanoramaPasses.IFloats
        {
            anchors.Clear();
            for (int i = 0; i < lifts.Count; i++)
            {
                anchors.Add(lifts.Get(i).Base.x);
                anchors.Add(lifts.Get(i).Base.y);
            }
            for (int i = 0; i < buildings.Count; i++)
                if (buildings.Get(i).Lodge != 0)
                {
                    anchors.Add(buildings.Get(i).X);
                    anchors.Add(buildings.Get(i).Z);
                }
        }

        /// <summary>The base anchor: the lodge-kind building nearest the lift bases' center when one stands within BaseLodgeM of it, else the
        /// lift base nearest that center. False without lifts.</summary>
        public static bool BaseAnchor<TL, TB>(ref TL lifts, ref TB buildings, out float2 at)
            where TL : struct, PanoramaPasses.IItems<PanoLift> where TB : struct, PanoramaPasses.IItems<PanoBuilding>
        {
            at = default;
            if (lifts.Count == 0)
                return false;
            float2 c = float2.zero;
            for (int i = 0; i < lifts.Count; i++)
                c += lifts.Get(i).Base;
            c /= lifts.Count;
            float best = BaseLodgeM * BaseLodgeM;
            bool lodge = false;
            for (int i = 0; i < buildings.Count; i++)
            {
                PanoBuilding b = buildings.Get(i);
                if (b.Lodge == 0)
                    continue;
                float d = math.distancesq(new float2(b.X, b.Z), c);
                if (d < best)
                {
                    best = d;
                    at = new float2(b.X, b.Z);
                    lodge = true;
                }
            }
            if (lodge)
                return true;
            best = float.MaxValue;
            for (int i = 0; i < lifts.Count; i++)
            {
                float d = math.distancesq(lifts.Get(i).Base, c);
                if (d < best)
                {
                    best = d;
                    at = lifts.Get(i).Base;
                }
            }
            return true;
        }

        /// <summary>The distance (m, plan) from a point to the nearest anchor (x, z pairs); a large number without anchors.</summary>
        public static float AnchorDist<TF>(ref TF anchors, float2 p) where TF : struct, PanoramaPasses.IFloats
        {
            float best = float.MaxValue;
            for (int k = 0; k + 1 < anchors.Count; k += 2)
                best = math.min(best, math.distancesq(new float2(anchors.Get(k), anchors.Get(k + 1)), p));
            return best < float.MaxValue ? math.sqrt(best) : 1e9f;
        }

        // ---- selection ------------------------------------------------------------------------------------------------------------------

        private static float EdgeDist<TF>(ref TF cand, int at, float2 p) where TF : struct, PanoramaPasses.IFloats
        {
            int n = Count(ref cand, at);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
                best = math.min(best, math.distancesq(PlanPt(ref cand, at, i), p));
            return math.sqrt(best);
        }

        private static float EdgeAnchorDist<TF>(ref TF cand, int at, ref TF anchors) where TF : struct, PanoramaPasses.IFloats
        {
            int n = Count(ref cand, at);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
                best = math.min(best, AnchorDist(ref anchors, PlanPt(ref cand, at, i)));
            return best;
        }

        private static float EdgeLen<TF>(ref TF cand, int at) where TF : struct, PanoramaPasses.IFloats
        {
            int n = Count(ref cand, at);
            float s = 0f;
            for (int i = 1; i < n; i++)
                s += math.distance(PlanPt(ref cand, at, i - 1), PlanPt(ref cand, at, i));
            return s;
        }

        private static float2 EndPt<TF>(ref TF cand, int at, bool last) where TF : struct, PanoramaPasses.IFloats =>
            PlanPt(ref cand, at, last ? Count(ref cand, at) - 1 : 0);

        private static bool Joins<TF>(ref TF cand, int a, int b) where TF : struct, PanoramaPasses.IFloats
        {
            float j = JoinM * JoinM;
            for (int ea = 0; ea < 2; ea++)
                for (int eb = 0; eb < 2; eb++)
                    if (math.distancesq(EndPt(ref cand, a, ea == 1), EndPt(ref cand, b, eb == 1)) < j)
                        return true;
            return false;
        }

        /// <summary>The kept roads of the candidate records (the snapshot's road edges in its box), joined into named roads, into
        /// <paramref name="outRoads"/> (cleared first): the access road first, then the small roads near the resort, then the major roads and
        /// highways by their distance from the base anchor (nearest first), so a full list drops the far ones. A record that would pass
        /// <paramref name="maxFloats"/> is left out. <paramref name="work"/> and <paramref name="chain"/> are scratch. Returns the records written.</summary>
        public static int SelectRoads<TF>(ref TF cand, ref TF anchors, float2 baseAt, bool hasBase, ref TF work, ref TF chain, ref TF outRoads, int maxFloats)
            where TF : struct, PanoramaPasses.IFloats
        {
            outRoads.Clear();
            work.Clear();
            int e = 0;
            for (int at = 0; at + Head <= cand.Count; at = Next(ref cand, at))
            {
                int kind = (int)cand.Get(at + 2);
                bool keep = kind != KindSmall || EdgeAnchorDist(ref cand, at, ref anchors) < NearM;
                work.Add(at);
                work.Add(float.MaxValue);   // cost
                work.Add(-1f);              // previous edge
                work.Add(0f);               // state: 0 unseen, 1 reached, 2 settled
                work.Add(keep ? kind : -1f);
                work.Add(0f);               // used by a written record
                e++;
            }
            if (e == 0)
                return 0;
            // the access road: from the edge nearest the base anchor along shared ends to the first major road (edge costs = lengths)
            if (hasBase)
            {
                int src = -1;
                float bestD = float.MaxValue;
                for (int i = 0; i < e; i++)
                {
                    float d = EdgeDist(ref cand, (int)work.Get(i * WorkStride), baseAt);
                    if (d < bestD)
                    {
                        bestD = d;
                        src = i;
                    }
                }
                if (src >= 0 && (int)cand.Get((int)work.Get(src * WorkStride) + 2) == KindSmall && bestD < NearM)
                {
                    work.Set(src * WorkStride + 1, 0f);
                    work.Set(src * WorkStride + 3, 1f);
                    int found = -1;
                    for (int iter = 0; iter < e && found < 0; iter++)
                    {
                        int cur = -1;
                        float cc = float.MaxValue;
                        for (int i = 0; i < e; i++)
                            if (work.Get(i * WorkStride + 3) == 1f && work.Get(i * WorkStride + 1) < cc)
                            {
                                cc = work.Get(i * WorkStride + 1);
                                cur = i;
                            }
                        if (cur < 0)
                            break;
                        work.Set(cur * WorkStride + 3, 2f);
                        int cat = (int)work.Get(cur * WorkStride);
                        if ((int)cand.Get(cat + 2) != KindSmall)
                        {
                            found = cur;
                            break;
                        }
                        float next = cc + EdgeLen(ref cand, cat);
                        for (int i = 0; i < e; i++)
                        {
                            if (work.Get(i * WorkStride + 3) == 2f || next >= work.Get(i * WorkStride + 1))
                                continue;
                            if (!Joins(ref cand, cat, (int)work.Get(i * WorkStride)))
                                continue;
                            work.Set(i * WorkStride + 1, next);
                            work.Set(i * WorkStride + 2, cur);
                            work.Set(i * WorkStride + 3, 1f);
                        }
                    }
                    for (int i = found >= 0 ? (int)work.Get(found * WorkStride + 2) : -1, guard = 0; i >= 0 && guard < e; i = (int)work.Get(i * WorkStride + 2), guard++)
                        work.Set(i * WorkStride + 4, KindAccess);
                }
            }
            // written: access, small, then the major roads and highways in distance bands from the base (or the anchors)
            int written = 0;
            for (int cls = 0; cls < 2 + 9; cls++)
                for (int i = 0; i < e; i++)
                {
                    int kk = (int)work.Get(i * WorkStride + 4);
                    if (kk < 0 || work.Get(i * WorkStride + 5) != 0f)
                        continue;
                    if (cls == 0 && kk != KindAccess || cls == 1 && kk != KindSmall || cls >= 2 && kk != KindMajor && kk != KindHighway)
                        continue;
                    if (cls >= 2)
                    {
                        int at = (int)work.Get(i * WorkStride);
                        float d = hasBase ? EdgeDist(ref cand, at, baseAt) : EdgeAnchorDist(ref cand, at, ref anchors);
                        int band = math.min(8, (int)(d / 500f));
                        if (band != cls - 2)
                            continue;
                    }
                    if (WriteChain(ref cand, ref work, ref chain, e, i, ref outRoads, maxFloats))
                        written++;
                }
            return written;
        }

        /// <summary>Is edge j a free member of edge i's road (same kept kind, the same name)?</summary>
        private static bool SameRoad<TF>(ref TF cand, ref TF work, int i, int j) where TF : struct, PanoramaPasses.IFloats =>
            work.Get(j * WorkStride + 5) == 0f && work.Get(j * WorkStride + 4) == work.Get(i * WorkStride + 4)
            && cand.Get((int)work.Get(j * WorkStride) + 3) == cand.Get((int)work.Get(i * WorkStride) + 3);

        /// <summary>The edge after point p in edge i's road: a free edge of the same road with an end at p (sign: +1 forward, -1 reversed,
        /// index + 1 in the magnitude), 0 when none. Edges marked <paramref name="mark"/> in the used field are skipped too.</summary>
        private static int Link<TF>(ref TF cand, ref TF work, int e, int i, float2 p, float mark) where TF : struct, PanoramaPasses.IFloats
        {
            float j2 = JoinM * JoinM;
            for (int j = 0; j < e; j++)
            {
                if (j == i || work.Get(j * WorkStride + 5) == mark || !SameRoad(ref cand, ref work, i, j))
                    continue;
                int at = (int)work.Get(j * WorkStride);
                if (math.distancesq(EndPt(ref cand, at, false), p) < j2)
                    return j + 1;
                if (math.distancesq(EndPt(ref cand, at, true), p) < j2)
                    return -(j + 1);
            }
            return 0;
        }

        /// <summary>Writes edge i's road: unnamed and small roads as one edge; a named one joined end to end with the free edges of its
        /// name and kind (walk back to the road's first edge, then forward).</summary>
        private static bool WriteChain<TF>(ref TF cand, ref TF work, ref TF chain, int e, int i, ref TF outRoads, int maxFloats)
            where TF : struct, PanoramaPasses.IFloats
        {
            int at0 = (int)work.Get(i * WorkStride);
            int kind = (int)work.Get(i * WorkStride + 4), name = (int)cand.Get(at0 + 3);
            chain.Clear();
            if (!Named(kind, name))
            {
                chain.Add(i + 1);
            }
            else
            {
                // back: from i's first point, mark the walk with -1 so a loop ends
                const float Walk = -1f;
                int head = i + 1;
                work.Set(i * WorkStride + 5, Walk);
                float2 p = EndPt(ref cand, at0, false);
                for (int guard = 0; guard < e; guard++)
                {
                    int l = Link(ref cand, ref work, e, i, p, Walk);
                    if (l == 0)
                        break;
                    int j = math.abs(l) - 1;
                    work.Set(j * WorkStride + 5, Walk);
                    // reached by its last point (+): it runs toward p, its first point is the new head end; by its first point (-): reversed
                    int atj = (int)work.Get(j * WorkStride);
                    head = l > 0 ? -(j + 1) : (j + 1);
                    p = EndPt(ref cand, atj, l > 0);
                }
                // clear the walk marks
                for (int j = 0; j < e; j++)
                    if (work.Get(j * WorkStride + 5) == Walk)
                        work.Set(j * WorkStride + 5, 0f);
                // forward from the head
                int cur = head;
                for (int guard = 0; guard < e && cur != 0; guard++)
                {
                    int j = math.abs(cur) - 1;
                    chain.Add(cur);
                    work.Set(j * WorkStride + 5, 2f);
                    int atj = (int)work.Get(j * WorkStride);
                    float2 tail = EndPt(ref cand, atj, cur > 0);
                    cur = Link(ref cand, ref work, e, i, tail, 2f);
                }
                for (int k = 0; k < chain.Count; k++)
                    work.Set(((int)math.abs(chain.Get(k)) - 1) * WorkStride + 5, 0f);
            }
            int total = 0;
            for (int k = 0; k < chain.Count; k++)
                total += Count(ref cand, (int)work.Get(((int)math.abs(chain.Get(k)) - 1) * WorkStride)) - (k > 0 ? 1 : 0);
            if (total < 2 || outRoads.Count + Head + 3 * total > maxFloats)
            {
                // too long for what is left: the edges stay unused (a later, shorter road may still fit)
                return false;
            }
            outRoads.Add(total);
            outRoads.Add(cand.Get(at0 + 1));
            outRoads.Add(kind);
            outRoads.Add(Named(kind, name) ? name : -1f);
            for (int k = 0; k < chain.Count; k++)
            {
                int c = (int)chain.Get(k), j = math.abs(c) - 1, at = (int)work.Get(j * WorkStride), n = Count(ref cand, at);
                work.Set(j * WorkStride + 5, 1f);
                for (int q = k > 0 ? 1 : 0; q < n; q++)
                {
                    float3 pt = Pt(ref cand, at, c > 0 ? q : n - 1 - q);
                    outRoads.Add(pt.x);
                    outRoads.Add(pt.y);
                    outRoads.Add(pt.z);
                }
            }
            return true;
        }

        // ---- the foreground band ----------------------------------------------------------------------------------------------------------

        /// <summary>Is there a kept road point within FrameM of the base anchor (the frame then keeps the bottom band for the roads)?</summary>
        public static bool HasBandRoad<TF>(ref TF roads, float2 baseAt, bool hasBase) where TF : struct, PanoramaPasses.IFloats
        {
            if (!hasBase)
                return false;
            float r2 = FrameM * FrameM;
            for (int at = 0; at + Head <= roads.Count; at = Next(ref roads, at))
                for (int i = 0; i < Count(ref roads, at); i++)
                    if (math.distancesq(PlanPt(ref roads, at, i), baseAt) < r2)
                        return true;
            return false;
        }

        /// <summary>The lowest screen "up" (PanoramaRules.UpOf) of the kept road points within FrameM of the base anchor; float.MaxValue
        /// when none.</summary>
        public static float BandRoadUp<TF, TT, TH>(ref TF roads, ref TH field, ref TT ftab, ref TT ctab, in PanoramaRules.View v, float2 baseAt)
            where TF : struct, PanoramaPasses.IFloats where TT : struct, TrailMapRules.IFloatGrid where TH : struct, PanoramaRules.IHeightField
        {
            float r2 = FrameM * FrameM, low = float.MaxValue;
            for (int at = 0; at + Head <= roads.Count; at = Next(ref roads, at))
                for (int i = 0; i < Count(ref roads, at); i++)
                {
                    float2 q = PlanPt(ref roads, at, i);
                    if (math.distancesq(q, baseAt) >= r2)
                        continue;
                    float d = PanoramaRules.DepthOf(v, q.x, q.y);
                    low = math.min(low, PanoramaRules.UpOf(ref ftab, ref ctab, v, d, field.Height(q.x, q.y)));
                }
            return low;
        }

        /// <summary>The frame's lower bound with the band: the content's <paramref name="uMin"/> lowered to the road's
        /// <paramref name="roadUp"/>, by at most FrameShare of the content's span.</summary>
        public static float BandUMin(float uMin, float uMax, float roadUp) =>
            roadUp < uMin ? math.max(roadUp, uMin - FrameShare * (uMax - uMin)) : uMin;

        // ---- a name along a curve -----------------------------------------------------------------------------------------------------------

        /// <summary>The sketch treatment of the game-font road lettering (option C): tracking (em), the largest per-glyph turn (degrees) and
        /// baseline shift (em), both by a fixed hash of the glyph's index and the name.</summary>
        public const float SketchTrackEm = 0.12f, SketchTurnDeg = 3.2f, SketchShiftEm = 0.05f;

        /// <summary>The sketch jitter of glyph <paramref name="i"/> of a name with seed <paramref name="seed"/>: x = turn (degrees), y = baseline
        /// shift (em). Deterministic.</summary>
        public static float2 Jitter(int i, uint seed)
        {
            float a = PanoramaRules.Hash01(seed * 7919u + (uint)i * 104729u + 17u) * 2f - 1f;
            float b = PanoramaRules.Hash01(seed * 6151u + (uint)i * 7727u + 3u) * 2f - 1f;
            return new float2(a * SketchTurnDeg, b * SketchShiftEm);
        }
    }
}
