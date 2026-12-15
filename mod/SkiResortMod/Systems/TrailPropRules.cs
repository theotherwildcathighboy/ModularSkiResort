// Where snow guns, hydrants and light masts stand along a trail's edges. A trail has a spine and a width, not a ring, so the walk runs
// along the two walls (spine +- half width). SkiRunPropSystem.Placer.cs does the entities (same Diff and prop table as the area walk).
// Guns and hydrants stand when the trail has Snowmaking, masts when it has Lights: the flags, never the count, decide snow and the bill.
// Masts alternate both walls every MastSpacingM so their pools overlap across the run (TrailLightRules has the light of one mast).
// Props stand EdgeOutsideM outside the wall, so a base never sits on the snow band.
// Pure: System, System.Collections.Generic, Unity.Mathematics. Linked into tests/TrailBatch (TB-P).
// Engine notes: EngineNotes/TrailPropRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class TrailPropRules
    {
        public const float EdgeOutsideM = 1.5f;
        public const float EndClearM = 10f;
        public const float BothSidesFromM = 40f;
        public const int MinSpacingM = 10;
        public const int MaxSpacingM = 400;
        /// <summary>A lit trail's mast spacing at 100 % density: masts alternate walls, so
        /// each wall has one every 80 m and the pools of the two walls interleave (TrailLightRules.Wash, TrailBatch TB-L).</summary>
        public const int MastSpacingM = 40;
        public const float MastClearM = RunPropPlacerRules.MastClearM;
        /// <summary>A lit trail's wall mast keeps this far from a halfpipe mast: the pipe's pairs light that section. Half the pipe's
        /// pair spacing (TerrainParkRules.MastSpacingM, 27.5 m) plus 1 m, above MinSpacingM. Owned here, not in TerrainParkRules, so a test host
        /// that compiles this file alone (MigrationBatch) builds; TrailBatch TB-PK12f pins the formula.</summary>
        public const float ParkMastKeepM = 14.75f;
        /// <summary>A lift station's plan radius plus a margin (UNVERIFIED per lift type): no trail dressing inside it (SkiRunPropSystem.Placer's
        /// keep-out circles, and the halfpipe's masts and flags: TerrainParkRules.DressBlocked).</summary>
        public const float StationKeepOutM = 16f;

        /// <summary>Bumped when the plan changes for the same input, so standing props re-place once.</summary>
        public const uint PlanVersion = 2;   // 2: masts every MastSpacingM on alternating walls

        private const int WalkGuns = 1, WalkMasts = 2;

        /// <summary>The spacing a trail walk uses: <paramref name="baseM"/> scaled by the density, 0 = off.</summary>
        public static int SpacingFor(int baseM, int densityPct)
        {
            if (baseM <= 0 || densityPct <= 0)
                return 0;
            int m = (int)Math.Round(baseM * 100.0 / densityPct, MidpointRounding.AwayFromZero);
            return m < MinSpacingM ? MinSpacingM : m > MaxSpacingM ? MaxSpacingM : m;
        }

        public static int GunBaseM(RunFeatures f) =>
            !f.Snowmaking ? 0 : f.IsCatTrack ? RunPropPlacerRules.GunSpacingCatTrackM : RunPropPlacerRules.GunSpacingSnowmakingM;

        public static int MastBaseM(RunFeatures f) => f.Lights ? MastSpacingM : 0;

        /// <summary>GunBaseM with a carried spacing (SkiTrail.PropGunM): the carried value when above 0 and the trail has guns.</summary>
        public static int GunBaseM(RunFeatures f, int carriedM)
        {
            int b = GunBaseM(f);
            return b > 0 && carriedM > 0 ? carriedM : b;
        }

        /// <summary>MastBaseM with a carried spacing (SkiTrail.PropLightM).</summary>
        public static int MastBaseM(RunFeatures f, int carriedM)
        {
            int b = MastBaseM(f);
            return b > 0 && carriedM > 0 ? carriedM : b;
        }

        /// <summary>The value a converted trail carries: the old run area's spacing when it stood props (above 0) and differs from the
        /// trail's own base; else 0 (the default, so a later default change reaches it). <paramref name="trailBaseM"/> = GunBaseM or
        /// MastBaseM of the new trail.</summary>
        public static int CarriedSpacing(int oldSpacingM, int trailBaseM)
        {
            return oldSpacingM > 0 && trailBaseM > 0 && oldSpacingM != trailBaseM ? oldSpacingM : 0;
        }

        /// <summary>The mast spacing a converted trail carries: the old run area's light default (RunPropPlacerRules.LightSpacingNightM,
        /// 90 m, never the player's choice) carries 0, so the trail takes its own MastSpacingM and a converted night run gets the full wash;
        /// any other value is CarriedSpacing against MastBaseM.</summary>
        public static int CarriedMastSpacing(int oldSpacingM, RunFeatures f) =>
            oldSpacingM == RunPropPlacerRules.LightSpacingNightM ? 0 : CarriedSpacing(oldSpacingM, MastBaseM(f));

        /// <summary>The plan of one trail, masts first, then guns and hydrants. <paramref name="heights"/> (one per spine point, may be null)
        /// tilts the masts downhill. <paramref name="blocked"/> (may be null) rejects a slot (another trail's surface). <paramref name="keepOut"/>
        /// (xy = center, z = radius; may be null) rejects a slot within a circle. Same input, same plan, bit for bit.</summary>
        public static void Plan(TrailShape shape, float[] heights, byte kind, int flags, int densityPct, Func<float2, bool> blocked,
            float3[] keepOut, List<PlacedProp> into)
        {
            Plan(shape, heights, kind, flags, 0, 0, densityPct, blocked, keepOut, into);
        }

        /// <summary>Plan with the trail's carried spacings (SkiTrail.PropGunM, PropLightM; 0 = the kind's default).</summary>
        public static void Plan(TrailShape shape, float[] heights, byte kind, int flags, int carriedGunM, int carriedLightM, int densityPct,
            Func<float2, bool> blocked, float3[] keepOut, List<PlacedProp> into) =>
            Plan(shape, heights, kind, flags, carriedGunM, carriedLightM, densityPct, blocked, keepOut, null, into);

        /// <summary>Plan with the halfpipe masts that stand on this trail (<paramref name="parkMasts"/>, plan points; may be null).</summary>
        public static void Plan(TrailShape shape, float[] heights, byte kind, int flags, int carriedGunM, int carriedLightM, int densityPct,
            Func<float2, bool> blocked, float3[] keepOut, IList<float2> parkMasts, List<PlacedProp> into)
        {
            into.Clear();
            if (shape == null || shape.Count < 2)
                return;
            RunFeatures f = TrailRules.FeaturesOf(kind, flags);
            int gunM = SpacingFor(GunBaseM(f, carriedGunM), densityPct), mastM = SpacingFor(MastBaseM(f, carriedLightM), densityPct);
            if (gunM <= 0 && mastM <= 0)
                return;
            float meanWidth = 0f;
            for (int i = 0; i < shape.Count; i++)
                meanWidth += shape.Width[i];
            meanWidth /= shape.Count;
            bool both = meanWidth >= BothSidesFromM;
            Edge left = Edge.Of(shape, heights, +1), right = Edge.Of(shape, heights, -1);
            if (left == null || right == null)
                return;
            uint seed = Seed(shape, kind);
            if (mastM > 0)
                Walk(left, right, true, -1, mastM, seed, true, blocked, keepOut, null, parkMasts, into);   // masts: both walls on every trail
            if (gunM > 0)
            {
                var masts = new List<float2>(into.Count + (parkMasts?.Count ?? 0));
                for (int i = 0; i < into.Count; i++)
                    masts.Add(new float2(into[i].X, into[i].Z));
                if (parkMasts != null)
                    masts.AddRange(parkMasts);
                Walk(left, right, both, +1, gunM, seed, false, blocked, keepOut, masts, null, into);
            }
        }

        /// <summary>A hash of what the plan reads from the trail's shape, kind and features and the density (not the neighbors: PlanKey adds
        /// them).</summary>
        public static uint Key(TrailShape shape, byte kind, int flags, int densityPct)
        {
            unchecked
            {
                RunFeatures f = TrailRules.FeaturesOf(kind, flags);
                uint h = 2166136261u;
                h = Mix(h, PlanVersion);
                h = Mix(h, kind);
                h = Mix(h, (uint)SpacingFor(GunBaseM(f), densityPct));
                h = Mix(h, (uint)SpacingFor(MastBaseM(f), densityPct));
                int n = shape?.Count ?? 0;
                for (int i = 0; i < n; i++)
                {
                    h = Mix(h, (uint)(int)Math.Round(shape.Pos[i].x * 10.0));
                    h = Mix(h, (uint)(int)Math.Round(shape.Pos[i].y * 10.0));
                    h = Mix(h, (uint)(int)Math.Round(shape.Width[i] * 10.0));
                }
                return h;
            }
        }

        /// <summary>The key of everything one trail's plan reads: from the trail itself (Key, the carried spacings, the terrain under its
        /// spine (<paramref name="heightsKey"/> from HeightsHash: the masts tilt downhill), and for a lit park its features,
        /// <paramref name="parkKey"/> from MixFeature) and from the rest of the map within its reach (<paramref name="neighborsKey"/> from
        /// NeighborsKey). Equal keys plan the same props, so the placer re-plans only a trail whose key moved: a flag that changes no prop
        /// (open, closed, signs off, a park without lights or without features) re-plans nothing, and an edit re-plans the edited trail and
        /// the trails within its reach only.</summary>
        public static uint PlanKey(TrailShape shape, byte kind, int flags, int carriedGunM, int carriedLightM, int densityPct, uint parkKey,
            uint heightsKey, uint neighborsKey)
        {
            unchecked
            {
                RunFeatures f = TrailRules.FeaturesOf(kind, flags);
                uint h = Key(shape, kind, flags, densityPct);
                h = Mix(h, (uint)SpacingFor(GunBaseM(f, carriedGunM), densityPct));
                h = Mix(h, (uint)SpacingFor(MastBaseM(f, carriedLightM), densityPct));
                bool litPark = (flags & TrailRules.FlagPark) != 0 && (flags & TrailRules.FlagLights) != 0;
                h = Mix(h, litPark ? parkKey : 0u);
                h = Mix(h, heightsKey);
                return Mix(h, neighborsKey);
            }
        }

        /// <summary>A box (xmin, zmin, xmax, zmax) that overlaps nothing.</summary>
        public static readonly float4 NoBox = new float4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);

        /// <summary>Slack (m) on the reach tests, so float rounding never drops a true neighbor (a false one only costs a re-plan).</summary>
        public const float ReachSlackM = 1f;

        /// <summary>One trail of the map as another trail's plan sees it: where its surface can block a slot (SurfaceBox, or a bowl's mask
        /// bounds) and the hash of that surface (ShapeHash, plus a bowl's outline points x 31).</summary>
        public struct PlanNeighbor
        {
            public float4 Box;
            public uint Hash;
        }

        /// <summary>Where TrailRules.Hits (margin 0) can be true: within half the width at the nearest spine point, so inside the spine's
        /// bounds grown by half the widest width.</summary>
        public static float4 SurfaceBox(TrailShape s) => SpineBox(s, 0f);

        /// <summary>Where the trail's prop slots can stand: on its walls (Edge.Of: half the width plus EdgeOutsideM from a spine point, and
        /// between two such points), so inside the spine's bounds grown by half the widest width plus EdgeOutsideM.</summary>
        public static float4 SlotBox(TrailShape s) => SpineBox(s, EdgeOutsideM);

        private static float4 SpineBox(TrailShape s, float extraM)
        {
            if (s == null || s.Count < 2)
                return NoBox;
            float2 lo = s.Pos[0], hi = s.Pos[0];
            float w = 0f;
            for (int i = 0; i < s.Count; i++)
            {
                lo = math.min(lo, s.Pos[i]);
                hi = math.max(hi, s.Pos[i]);
                w = math.max(w, s.Width[i]);
            }
            float pad = w * 0.5f + extraM;
            return new float4(lo - pad, hi + pad);
        }

        /// <summary>The box grown to hold <paramref name="pts"/> (may be null).</summary>
        public static float4 Include(float4 box, IList<float2> pts)
        {
            if (pts != null)
                for (int i = 0; i < pts.Count; i++)
                    box = new float4(math.min(box.xy, pts[i]), math.max(box.zw, pts[i]));
            return box;
        }

        public static float4 Grow(float4 box, float m) => new float4(box.xy - m, box.zw + m);

        public static bool Overlaps(float4 a, float4 b) => a.x <= b.z && b.x <= a.z && a.y <= b.w && b.y <= a.w;

        /// <summary>A trail whose surface lies in <paramref name="box"/> can block a slot or a pipe mast of the trail whose reach it is
        /// (TrailRules.Hits / CoverageRules.Hits are false outside the box). The placer's plan reads exactly these trails.</summary>
        public static bool Touches(float4 reach, float4 box) => Overlaps(Grow(reach, ReachSlackM), box);

        /// <summary>The rest of the map one trail's plan reads, as a key (PlanKey's neighborsKey). <paramref name="reach"/> = SlotBox, with
        /// the trail's halfpipe mast points included. It sums the hash of each trail that Touches the reach (the trail itself too: a bowl's own
        /// mask blocks its fall line's walls), each lift station within StationKeepOutM of it (the slots' keep-out circles, the pipe masts'
        /// clear rule) and each lift line chord within <paramref name="lineClearM"/> of it (<paramref name="lines"/> is null unless the trail
        /// stands pipe masts: only their clear rule reads lines). Summed, so the order does not matter. A trail, station or line outside the
        /// reach cannot change the plan, so its edit leaves this key alone.</summary>
        public static uint NeighborsKey(float4 reach, IReadOnlyList<PlanNeighbor> trails, IList<float2> tops, IList<float2> bottoms,
            IList<float4> lines, float lineClearM)
        {
            unchecked
            {
                uint sum = 0u;
                if (trails != null)
                    for (int i = 0; i < trails.Count; i++)
                        if (Touches(reach, trails[i].Box))
                            sum += trails[i].Hash;
                float4 near = Grow(reach, StationKeepOutM + ReachSlackM);
                if (tops != null)
                    for (int i = 0; i < tops.Count; i++)
                        if (Overlaps(near, new float4(tops[i], tops[i])))
                            sum += PointHash(tops[i]) * 7u;
                if (bottoms != null)
                    for (int i = 0; i < bottoms.Count; i++)
                        if (Overlaps(near, new float4(bottoms[i], bottoms[i])))
                            sum += PointHash(bottoms[i]) * 11u;
                if (lines != null)
                {
                    float4 lineNear = Grow(reach, lineClearM + ReachSlackM);
                    for (int i = 0; i < lines.Count; i++)
                        if (Overlaps(lineNear, new float4(math.min(lines[i].xy, lines[i].zw), math.max(lines[i].xy, lines[i].zw))))
                            sum += LineHash(lines[i]) * 13u;
                }
                return sum;
            }
        }

        /// <summary>One saved park feature into a park key (its place, kind, size and flags: what TerrainParkRules.PipeMastPoints reads).</summary>
        public static uint MixFeature(uint h, int xCm, int zCm, int kind, int size, int flags)
        {
            unchecked
            {
                h = Mix(h, (uint)xCm);
                h = Mix(h, (uint)zCm);
                return Mix(h, (uint)(kind | size << 8 | flags << 16));
            }
        }

        /// <summary>The terrain heights under a trail's spine for its plan key, at 0.1 m (0 for null).</summary>
        public static uint HeightsHash(float[] heights)
        {
            if (heights == null)
                return 0u;
            uint h = 2166136261u;
            for (int i = 0; i < heights.Length; i++)
                h = Mix(h, (uint)(int)Math.Round(heights[i] * 10.0));
            return h;
        }

        /// <summary>A trail's surface for a neighbor's key (PlanNeighbor.Hash): its spine points and widths (0.1 m) and its kind.</summary>
        public static uint ShapeHash(TrailShape shape, byte kind) => Key(shape, kind, 0, 0);

        /// <summary>A point (a lift station, a bowl outline vertex) for NeighborsKey, at 0.1 m.</summary>
        public static uint PointHash(float2 p)
        {
            unchecked
            {
                uint h = Mix(2166136261u, (uint)(int)Math.Round(p.x * 10.0));
                return Mix(h, (uint)(int)Math.Round(p.y * 10.0));
            }
        }

        /// <summary>A lift line chord (xy to zw) for NeighborsKey, at 0.1 m.</summary>
        public static uint LineHash(float4 l) => unchecked(Mix(PointHash(l.xy), PointHash(l.zw)));

        /// <summary>One wall of the trail, offset EdgeOutsideM outward, as a polyline with its arc length and (when known) heights.</summary>
        private sealed class Edge
        {
            public float2[] P;
            public float[] Y;
            public double[] Cum;
            public double Length;
            public int Side;

            public static Edge Of(TrailShape s, float[] heights, int side)
            {
                int n = s.Count;
                var e = new Edge { P = new float2[n], Y = heights != null && heights.Length == n ? heights : null, Cum = new double[n], Side = side };
                for (int i = 0; i < n; i++)
                {
                    float2 a = s.Pos[i > 0 ? i - 1 : 0], b = s.Pos[i < n - 1 ? i + 1 : n - 1];
                    float2 t = b - a;
                    float len = math.length(t);
                    if (!(len > 1e-4f))
                        return null;
                    t /= len;
                    float2 leftN = new float2(-t.y, t.x);
                    e.P[i] = s.Pos[i] + side * leftN * (s.Width[i] * 0.5f + EdgeOutsideM);
                    if (i > 0)
                        e.Cum[i] = e.Cum[i - 1] + math.distance(e.P[i - 1], e.P[i]);
                }
                e.Length = e.Cum[n - 1];
                return e.Length > 1e-3 ? e : null;
            }

            /// <summary>Position, unit tangent and fall per meter (positive = downhill along the edge) at arc length s.</summary>
            public void At(double s, out float2 p, out float2 t, out float fall)
            {
                int n = P.Length;
                s = s < 0 ? 0 : s > Length ? Length : s;
                int i = Array.BinarySearch(Cum, s);
                if (i < 0)
                    i = ~i - 1;
                i = i < 0 ? 0 : i >= n - 1 ? n - 2 : i;
                double seg = Cum[i + 1] - Cum[i];
                float u = seg > 1e-9 ? (float)((s - Cum[i]) / seg) : 0f;
                p = math.lerp(P[i], P[i + 1], u);
                float2 d = P[i + 1] - P[i];
                float len = math.length(d);
                t = len > 1e-6f ? d / len : new float2(0f, 1f);
                fall = Y != null && seg > 1e-6 ? (float)((Y[i] - Y[i + 1]) / seg) : 0f;
            }
        }

        /// <summary>One walk. <paramref name="firstSide"/> is the wall slot 0 stands on (+1 left, -1 right); a narrow trail keeps it for
        /// every slot, a wide one alternates. Slots sit at (k + 0.5) x step along the reference (left) wall's length, mapped by share to the
        /// right wall, so the two walls of a bend stay level with each other.</summary>
        private static void Walk(Edge left, Edge right, bool both, int firstSide, int spacingM, uint seed, bool mastWalk,
            Func<float2, bool> blocked, float3[] keepOut, List<float2> masts, IList<float2> parkMasts, List<PlacedProp> into)
        {
            double usable = Math.Max(left.Length, right.Length) - 2.0 * EndClearM;
            int count = RunPropPlacerRules.ClosedSlots(usable, spacingM);
            if (count <= 0)
                return;
            double step = usable / count;
            for (int k = 0; k < count; k++)
            {
                int side = both && (k & 1) == 1 ? -firstSide : firstSide;
                Edge e = side > 0 ? left : right;
                double share = (EndClearM + (k + 0.5) * step) / (usable + 2.0 * EndClearM);
                double s = share * e.Length;
                e.At(s, out float2 p, out float2 t, out float fall);
                if (masts != null)
                {
                    for (int m = 0; m < masts.Count; m++)
                    {
                        if (math.distance(masts[m], p) >= MastClearM)
                            continue;
                        s = Math.Min(e.Length - EndClearM * 0.5, s + MastClearM);
                        e.At(s, out p, out t, out fall);
                        break;
                    }
                }
                if (blocked != null && blocked(p))
                    continue;
                if (mastWalk && NearAny(p, parkMasts, ParkMastKeepM))
                    continue;   // the halfpipe's own pairs light this section
                if (InKeepOut(p, keepOut))
                    continue;
                int prop = RunPropPlacerRules.Pick(seed, mastWalk, k);
                if (prop < 0)
                    continue;
                float fx = t.x, fz = t.y;
                // A mast on the right wall has the trail on its left (ccw); on the left wall, on its right.
                if (mastWalk && !MastAimRules.AimFromTangent(t.x, t.y, side < 0, fall, out fx, out fz))
                    continue;
                into.Add(new PlacedProp
                {
                    Prop = prop,
                    Class = RunPropPlacerRules.Props[prop].Class,
                    X = p.x,
                    Z = p.y,
                    FwdX = fx,
                    FwdZ = fz,
                    S = s,
                    Slot = k,
                });
            }
        }

        private static bool NearAny(float2 p, IList<float2> pts, float r)
        {
            if (pts == null)
                return false;
            for (int i = 0; i < pts.Count; i++)
                if (math.distancesq(p, pts[i]) < r * r)
                    return true;
            return false;
        }

        private static bool InKeepOut(float2 p, float3[] keepOut)
        {
            if (keepOut == null)
                return false;
            for (int i = 0; i < keepOut.Length; i++)
            {
                if (math.distancesq(p, keepOut[i].xy) < keepOut[i].z * keepOut[i].z)
                    return true;
            }
            return false;
        }

        private static uint Seed(TrailShape s, byte kind)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = Mix(h, (uint)(int)Math.Round(s.Pos[0].x * 10.0));
                h = Mix(h, (uint)(int)Math.Round(s.Pos[0].y * 10.0));
                return Mix(h, kind);
            }
        }

        private static uint Mix(uint h, uint v)
        {
            unchecked
            {
                return (h ^ v) * 16777619u;
            }
        }
    }

    /// <summary>TrailRules.Hits (margin 0) of a point on a set of trails, the same answer bit for bit, for the plan's slot test: a point
    /// outside a trail's surface box (grown by ReachSlackM) cannot hit it, and the nearest spine point is searched only in the chunks of
    /// ChunkSegments segments whose bounds lie within the best distance found so far (plus SkipSlackM). The kept segments run the same
    /// arithmetic in the same order as TrailRules.DistanceToSpine (strict less-than, so a tie keeps the first segment), so the nearest point
    /// and its width match. Reused across plans (Clear, Add); main thread.</summary>
    internal sealed class TrailSurfaceHits
    {
        /// <summary>Segments per chunk.</summary>
        public const int ChunkSegments = 8;
        /// <summary>A chunk is skipped only when its bounds lie this much farther than the best distance: above any float rounding of the
        /// distances at map coordinates (an ulp at 8 km is 1 mm).</summary>
        public const float SkipSlackM = 0.05f;

        private readonly List<TrailShape> m_Shapes = new List<TrailShape>();
        private readonly List<float4> m_Boxes = new List<float4>();
        private readonly List<float4[]> m_Chunks = new List<float4[]>();
        private readonly List<float4[]> m_Pool = new List<float4[]>();

        public int Count => m_Shapes.Count;

        /// <summary>Distance evaluations of single segments since the last Clear (the cost the plan line reports).</summary>
        public int Segments { get; private set; }

        public void Clear()
        {
            for (int i = 0; i < m_Chunks.Count; i++)
                if (m_Chunks[i] != null)
                    m_Pool.Add(m_Chunks[i]);
            m_Shapes.Clear();
            m_Boxes.Clear();
            m_Chunks.Clear();
            Segments = 0;
        }

        /// <summary>Adds a trail; returns its index for Hits.</summary>
        public int Add(TrailShape s)
        {
            m_Shapes.Add(s);
            int n = s == null ? 0 : s.Count;
            if (n < 2)
            {
                m_Boxes.Add(TrailPropRules.NoBox);
                m_Chunks.Add(null);
                return m_Shapes.Count - 1;
            }
            m_Boxes.Add(TrailPropRules.Grow(TrailPropRules.SurfaceBox(s), TrailPropRules.ReachSlackM));
            int chunks = (n - 1 + ChunkSegments - 1) / ChunkSegments;
            float4[] c = Rent(chunks);
            for (int k = 0; k < chunks; k++)
            {
                int first = 1 + k * ChunkSegments, last = math.min(n - 1, first + ChunkSegments - 1);
                float2 lo = s.Pos[first - 1], hi = lo;
                for (int i = first; i <= last; i++)
                {
                    lo = math.min(lo, s.Pos[i]);
                    hi = math.max(hi, s.Pos[i]);
                }
                c[k] = new float4(lo, hi);
            }
            m_Chunks.Add(c);
            return m_Shapes.Count - 1;
        }

        private float4[] Rent(int length)
        {
            for (int i = m_Pool.Count - 1; i >= 0; i--)
                if (m_Pool[i].Length >= length)
                {
                    float4[] a = m_Pool[i];
                    m_Pool.RemoveAt(i);
                    return a;
                }
            return new float4[math.max(length, 16)];
        }

        /// <summary>TrailRules.Hits(shape <paramref name="index"/>, <paramref name="p"/>, 0, out _).</summary>
        public bool Hits(int index, float2 p)
        {
            float4 b = m_Boxes[index];
            if (p.x < b.x || p.y < b.y || p.x > b.z || p.y > b.w)
                return false;
            TrailShape s = m_Shapes[index];
            float4[] c = m_Chunks[index];
            int n = s.Count, chunks = (n - 1 + ChunkSegments - 1) / ChunkSegments;
            // the chunk with the nearest bounds gives an upper bound of the nearest distance
            int guessChunk = 0;
            float guessLb = float.MaxValue;
            for (int k = 0; k < chunks; k++)
            {
                float lb = BoundsDistance(c[k], p);
                if (lb < guessLb)
                {
                    guessLb = lb;
                    guessChunk = k;
                }
            }
            float guess = ChunkMin(s, guessChunk, p, float.MaxValue, out _, out _);
            float cut = guess + SkipSlackM;
            // the walk in segment order, as DistanceToSpine, over the chunks that can hold a point no farther than the guess
            float best = float.MaxValue, widthM = 0f;
            for (int k = 0; k < chunks; k++)
            {
                if (BoundsDistance(c[k], p) > cut)
                    continue;
                best = ChunkMin(s, k, p, best, out float w, out bool improved);
                if (improved)
                    widthM = w;
            }
            return best <= widthM * 0.5f;
        }

        /// <summary>DistanceToSpine's loop over one chunk's segments, starting from <paramref name="best"/>: the new best and its width
        /// (<paramref name="improved"/> when a segment of this chunk set it).</summary>
        private float ChunkMin(TrailShape s, int chunk, float2 p, float best, out float widthM, out bool improved)
        {
            int n = s.Count, first = 1 + chunk * ChunkSegments, last = math.min(n - 1, first + ChunkSegments - 1);
            widthM = 0f;
            improved = false;
            for (int i = first; i <= last; i++)
            {
                float2 a = s.Pos[i - 1], b = s.Pos[i];
                float2 ab = b - a;
                float len2 = math.lengthsq(ab);
                float t = len2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
                float d = math.distance(p, a + ab * t);
                if (d < best)
                {
                    best = d;
                    widthM = math.lerp(s.Width[i - 1], s.Width[i], t);
                    improved = true;
                }
            }
            Segments += last - first + 1;
            return best;
        }

        private static float BoundsDistance(float4 box, float2 p)
        {
            float dx = math.max(math.max(box.x - p.x, p.x - box.z), 0f);
            float dz = math.max(math.max(box.y - p.y, p.y - box.w), 0f);
            return math.sqrt(dx * dx + dz * dz);
        }
    }

    /// <summary>The plan key each trail's standing props were planned on (the placer's memory, cleared on a load). Note marks a trail
    /// dirty when the key of its inputs moved; Planned stores the key of the inputs the plan itself read. The two can differ: at a load
    /// the first note runs before the lift census knows the stations, so a note-time key would make the next trail change re-plan
    /// every trail.</summary>
    internal sealed class TrailPlanKeys<T>
    {
        private readonly Dictionary<T, uint> m_Keys = new Dictionary<T, uint>();
        private readonly List<T> m_Gone = new List<T>();

        public int Count => m_Keys.Count;

        public void Clear() => m_Keys.Clear();

        /// <summary>True (and the key kept) when <paramref name="key"/> differs from the trail's last key or the trail has none.</summary>
        public bool Note(T trail, uint key)
        {
            if (m_Keys.TryGetValue(trail, out uint had) && had == key)
                return false;
            m_Keys[trail] = key;
            return true;
        }

        /// <summary>The trail was planned on <paramref name="key"/>.</summary>
        public void Planned(T trail, uint key) => m_Keys[trail] = key;

        public bool TryGet(T trail, out uint key) => m_Keys.TryGetValue(trail, out key);

        /// <summary>Drops the trails <paramref name="live"/> rejects.</summary>
        public void Keep(Func<T, bool> live)
        {
            m_Gone.Clear();
            foreach (T t in m_Keys.Keys)
                if (!live(t))
                    m_Gone.Add(t);
            foreach (T t in m_Gone)
                m_Keys.Remove(t);
        }
    }
}
