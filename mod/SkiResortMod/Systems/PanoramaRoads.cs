// PanoramaRoads.cs - the roads of the painted trail map (1.1 T352d, docs research 1.1 T352-DESIGN section 5): which road edges the painting
// keeps, how they join into named roads, how far they fade, the foreground band they open under the base, and the glyph layout of a name
// set along a curve. Pure code over the PanoramaPasses buffer interfaces (Unity.Mathematics only, no allocation, no exceptions), so the
// game's Burst snapshot job (PanoramaSystem.SnapshotJob), the passes (PanoramaPasses) and the host (tests/PanoramaBatch) run the same rules.
// Road records (RoadPts, and the snapshot's candidates): n, width m, kind, name, then n x (x, y, z) world points.
//   kind (KindOf, T356): KindSmall (a small road, alley or lane near the resort: painted, never named), KindMajor (speed limit MajorMps and up), KindHighway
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
        /// <summary>T356: a road without highway rules is a major road from MajorMps (m/s) up. The game's RoadData.m_SpeedLimit is the
        /// prefab value / 3.6 (decompile 1.7.0f1 Game.Prefabs/NetInitializeSystem.cs:2018); the test slot 7 capture on Corwen reads: highways
        /// 44.44-66.67, Medium Road 27.78, Small Road 22.22, Alley, Alley Oneway and Gravel Road 16.67. So MajorMps sits between the small and the
        /// medium road: medium roads and up are major (named, painted at any distance); small roads, alleys and gravel lanes are small (painted
        /// within NearM of the resort, never named unless they carry the access road). The prefab has no road class field to key on instead
        /// (RoadPrefab: m_SpeedLimit, m_HighwayRules, m_ZoneBlock, m_TrafficLights; Game.Prefabs.RoadFlags: UseHighwayRules is the only class bit).
        /// The old rule (15.2 m/s, "55 km/h") made every alley a major road: 0 small roads of 442 in slot 7.</summary>
        public const float MajorMps = 25f;

        /// <summary>T356: a road edge's kind from its prefab's RoadData: highway rules first, then the speed band (MajorMps).</summary>
        public static int KindOf(bool highwayRules, float speedMps) =>
            highwayRules ? KindHighway : speedMps >= MajorMps ? KindMajor : KindSmall;
        /// <summary>A small road within NearM (m) of a resort anchor is painted.</summary>
        public const float NearM = 250f;
        /// <summary>The access search reads small roads within AccessReachM (m) of the base anchor (the snapshot skips farther ones).</summary>
        public const float AccessReachM = 2500f;
        /// <summary>Two edge ends closer than JoinM (m, plan) join one named road into one record (most of the game's edges end on their node; T356: not all, AccessJoinM).</summary>
        public const float JoinM = 0.75f;
        /// <summary>T356: the access search joins two edges whose ends lie within AccessJoinM (m). The game's edge curves do not always end on
        /// their node: in the slot 7 Corwen capture 627 of 884 edge ends meet another end within 0.75 m, 216 more within 0.75-20 m (a side street's
        /// curve starts 8-12 m from the through road's node).</summary>
        public const float AccessJoinM = 12f;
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

        private static bool Joins<TF>(ref TF cand, int a, int b, float tol) where TF : struct, PanoramaPasses.IFloats
        {
            float j = tol * tol;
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
                    // T356: never from a highway (no lodge opens onto one; slot 7 Corwen's base sits beside an interchange)
                    if ((int)cand.Get((int)work.Get(i * WorkStride) + 2) == KindHighway)
                        continue;
                    float d = EdgeDist(ref cand, (int)work.Get(i * WorkStride), baseAt);
                    if (d < bestD)
                    {
                        bestD = d;
                        src = i;
                    }
                }
                if (src >= 0 && (int)cand.Get((int)work.Get(src * WorkStride) + 2) == KindMajor && bestD < NearM)
                {
                    // T356: the base opens onto a major road: that road (every edge of its name) is the access road, named first
                    int name = (int)cand.Get((int)work.Get(src * WorkStride) + 3);
                    for (int i = 0; i < e; i++)
                        if (i == src || name >= 0 && (int)work.Get(i * WorkStride + 4) == KindMajor && (int)cand.Get((int)work.Get(i * WorkStride) + 3) == name)
                            work.Set(i * WorkStride + 4, KindAccess);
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
                            if (!Joins(ref cand, cat, (int)work.Get(i * WorkStride), AccessJoinM))
                                continue;
                            work.Set(i * WorkStride + 1, next);
                            work.Set(i * WorkStride + 2, cur);
                            work.Set(i * WorkStride + 3, 1f);
                        }
                    }
                    for (int i = found >= 0 ? (int)work.Get(found * WorkStride + 2) : -1, guard = 0; i >= 0 && guard < e; i = (int)work.Get(i * WorkStride + 2), guard++)
                        work.Set(i * WorkStride + 4, KindAccess);
                    if (found < 0)
                    {
                        // T356: no chain of road edges reaches a bigger road (the box ends, or a path or a road with no RoadData lies between:
                        // slot 7 Corwen): the base's own street (the nearest edge and every small edge of its name) is the access road
                        int name = (int)cand.Get((int)work.Get(src * WorkStride) + 3);
                        for (int i = 0; i < e; i++)
                            if (i == src || name >= 0 && (int)cand.Get((int)work.Get(i * WorkStride) + 2) == KindSmall && (int)cand.Get((int)work.Get(i * WorkStride) + 3) == name)
                                work.Set(i * WorkStride + 4, KindAccess);
                    }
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

        // ---- T356: few road names (the painted map's rule) --------------------------------------------------------------------------------

        /// <summary>T356: a painted map names few roads. The poster names the access road and at most NamesPoster - 1 more; the panel the access
        /// road only (NamesPanel), one more at 2160 (NamesPanelLarge). At most TagsMax boxed highway tags per map (the highway's class, never the
        /// name's "Highway"). Road names are placed last, so they drop before badges, trail names and lift names.</summary>
        public const int NamesPoster = 3, NamesPanel = 1, NamesPanelLarge = 2, TagsMax = 1;
        /// <summary>The order a road kind's names are tried in (lower first): the access road, a highway, a major road; -1 = never named.</summary>
        public static int NameClass(int kind) => kind == KindAccess ? 0 : kind == KindHighway ? 1 : kind == KindMajor ? 2 : -1;

        /// <summary>T356: the named roads of an overlay (OvLines records: kind, index, n, n x (x, y, flags); LineRoad index = LineIndex) in the
        /// order their names are tried, into <paramref name="order"/> as (line index, visible length) pairs: by NameClass, then by the visible
        /// length (the sum over the road's records of the segments with both ends visible, x and y scaled by sx, sy), then by first appearance.</summary>
        public static void RankNames<TF>(ref TF lines, float sx, float sy, ref TF order) where TF : struct, PanoramaPasses.IFloats
        {
            order.Clear();
            for (int at = 0; at + 2 < lines.Count; at += 3 + 3 * (int)lines.Get(at + 2))
            {
                if ((int)lines.Get(at) != PanoramaPasses.LineRoad)
                    continue;
                int index = (int)lines.Get(at + 1), n = (int)lines.Get(at + 2);
                if (NameClass(LineKind(index)) < 0)
                    continue;
                float len = 0f;
                for (int i = 0; i + 1 < n; i++)
                {
                    int o = at + 3 + 3 * i;
                    if (((int)lines.Get(o + 2) & PanoramaPasses.FlagVisible) == 0 || ((int)lines.Get(o + 5) & PanoramaPasses.FlagVisible) == 0)
                        continue;
                    len += math.length(new float2((lines.Get(o + 3) - lines.Get(o)) * sx, (lines.Get(o + 4) - lines.Get(o + 1)) * sy));
                }
                int k = 0;
                while (k < order.Count && (int)order.Get(k) != index)
                    k += 2;
                if (k < order.Count)
                {
                    order.Set(k + 1, order.Get(k + 1) + len);
                    continue;
                }
                order.Add(index);
                order.Add(len);
            }
            // insertion sort, stable: class, then the longer visible road first
            for (int i = 2; i < order.Count; i += 2)
            {
                float ix = order.Get(i), il = order.Get(i + 1);
                int j = i - 2;
                while (j >= 0 && NameBefore((int)ix, il, (int)order.Get(j), order.Get(j + 1)))
                {
                    order.Set(j + 2, order.Get(j));
                    order.Set(j + 3, order.Get(j + 1));
                    j -= 2;
                }
                order.Set(j + 2, ix);
                order.Set(j + 3, il);
            }
        }

        private static bool NameBefore(int a, float la, int b, float lb)
        {
            int ca = NameClass(LineKind(a)), cb = NameClass(LineKind(b));
            return ca != cb ? ca < cb : la > lb;
        }

        /// <summary>T356: the base village cluster (map units): the visible building boxes (LineBox) whose center lies within ClusterSeedU of
        /// the base point, grown by every box within ClusterGapU of the union, the union padded by ClusterPadU. No road name but the access
        /// road's may touch it (the slot 7 Corwen base under 11 tags). False when no box is near the base. Twin: trailMapRules panoBaseCluster.</summary>
        public static bool BaseCluster<TF>(ref TF lines, float2 basePt, out float4 box) where TF : struct, PanoramaPasses.IFloats
        {
            box = new float4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            bool any = false;
            for (int at = 0; at + 2 < lines.Count; at += 3 + 3 * (int)lines.Get(at + 2))
            {
                if (!IsBox(ref lines, at, out float4 b))
                    continue;
                if (math.distance((b.xy + b.zw) * 0.5f, basePt) <= ClusterSeedU)
                {
                    box = new float4(math.min(box.xy, b.xy), math.max(box.zw, b.zw));
                    any = true;
                }
            }
            if (!any)
                return false;
            for (int round = 0; round < 8; round++)
            {
                bool grew = false;
                for (int at = 0; at + 2 < lines.Count; at += 3 + 3 * (int)lines.Get(at + 2))
                {
                    if (!IsBox(ref lines, at, out float4 b))
                        continue;
                    bool inside = b.x >= box.x && b.y >= box.y && b.z <= box.z && b.w <= box.w;
                    float gx = math.max(0f, math.max(box.x - b.z, b.x - box.z)), gy = math.max(0f, math.max(box.y - b.w, b.y - box.w));
                    if (inside || math.max(gx, gy) > ClusterGapU)
                        continue;
                    box = new float4(math.min(box.xy, b.xy), math.max(box.zw, b.zw));
                    grew = true;
                }
                if (!grew)
                    break;
            }
            box += new float4(-ClusterPadU, -ClusterPadU, ClusterPadU, ClusterPadU);
            return true;
        }

        /// <summary>The cluster rule's distances in map units (0..1000 over the painting; about 4 poster px per unit).</summary>
        public const float ClusterSeedU = 40f, ClusterGapU = 12f, ClusterPadU = 4f;

        private static bool IsBox<TF>(ref TF lines, int at, out float4 b) where TF : struct, PanoramaPasses.IFloats
        {
            b = default;
            if ((int)lines.Get(at) != PanoramaPasses.LineBox || (int)lines.Get(at + 2) < 4 || ((int)lines.Get(at + 5) & PanoramaPasses.FlagVisible) == 0)
                return false;
            float2 p0 = new float2(lines.Get(at + 3), lines.Get(at + 4)), p2 = new float2(lines.Get(at + 9), lines.Get(at + 10));
            b = new float4(math.min(p0, p2), math.max(p0, p2));
            return true;
        }

        // ---- T356: painted parking lots -----------------------------------------------------------------------------------------------------

        /// <summary>T356: a lot's paved patch in plan (m): center, long axis (unit), half length and half width, and its link to the road
        /// (HasLink: the patch's edge point nearest the road and the road point).</summary>
        public struct Lot
        {
            public float2 C, U;
            public float HalfL, HalfW;
            public float2 Edge, Join;
            public int HasLink;
        }

        /// <summary>The lot's size from its car spaces when the game gives no outline: LotM2PerSpace (a stall plus half its aisle) per space,
        /// LotAspect long to wide, at least LotMinM on a side. A road within LotRoadM sets the long axis (along the road) and the side; the
        /// patch keeps LotGapM off the road's edge and a LotLinkM wide paved link joins it. Stall rows: LotStallM deep, LotStallPitchM apart.</summary>
        public const float LotM2PerSpace = 25f, LotAspect = 1.6f, LotMinM = 14f, LotRoadM = 140f, LotGapM = 4f, LotLinkM = 7f;
        public const float LotStallM = 5f, LotStallPitchM = 2.6f;
        public const int LotTickMax = 60;

        /// <summary>T356: the patch of a lot of <paramref name="spaces"/> car spaces at <paramref name="p"/> (the places record's point: the lot
        /// building's position, else its lanes' centroid), set by the nearest road of <paramref name="roads"/> (PanoramaRoads records).</summary>
        public static Lot LotBox<TF>(float2 p, int spaces, ref TF roads) where TF : struct, PanoramaPasses.IFloats
        {
            float area = math.max(1, spaces) * LotM2PerSpace;
            float len = math.max(LotMinM, math.sqrt(area * LotAspect)), wid = math.max(LotMinM, area / len);
            var lot = new Lot { C = p, U = new float2(1f, 0f), HalfL = len * 0.5f, HalfW = wid * 0.5f };
            float best = LotRoadM * LotRoadM, roadW = 0f;
            float2 q = p, dir = new float2(1f, 0f);
            bool found = false;
            for (int at = 0; at + Head <= roads.Count; at = Next(ref roads, at))
            {
                int n = Count(ref roads, at);
                if ((int)roads.Get(at + 2) == KindHighway)
                    continue;   // a lot never opens onto a highway (highway rules: no driveways)
                for (int i = 0; i + 1 < n; i++)
                {
                    float2 a = PlanPt(ref roads, at, i), b = PlanPt(ref roads, at, i + 1), d = b - a;
                    float l2 = math.lengthsq(d);
                    if (l2 < 1e-4f)
                        continue;
                    float t = math.saturate(math.dot(p - a, d) / l2);
                    float2 c = a + d * t;
                    float dd = math.distancesq(c, p);
                    if (dd < best)
                    {
                        best = dd;
                        q = c;
                        dir = d / math.sqrt(l2);
                        roadW = roads.Get(at + 1);
                        found = true;
                    }
                }
            }
            if (!found)
                return lot;
            lot.U = dir;
            float2 nrm = new float2(-dir.y, dir.x);
            float side = math.dot(p - q, nrm);
            if (side < 0f)
            {
                nrm = -nrm;
                side = -side;
            }
            float need = roadW * 0.5f + LotGapM + lot.HalfW;
            if (side < need)
                lot.C = q + nrm * need + dir * math.dot(p - q, dir);
            lot.Edge = lot.C - nrm * lot.HalfW;
            lot.Join = q + dir * math.dot(lot.Edge - q, dir) + nrm * (roadW * 0.25f);
            lot.HasLink = 1;
            return lot;
        }
    }
}
