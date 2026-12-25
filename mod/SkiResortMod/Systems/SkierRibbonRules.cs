// SkierRibbonRules: a skier's skis or board stand on the drawn trail ribbon (TrailRibbonRules), not on the bare terrain under it.
// Pure (Unity.Mathematics + TrailRibbonRules), Burst-callable: SkiCarrierSystem's MoveJob adds the lift to the terrain height.
// The lift IS the ribbon's (TrailRibbonRules.LiftAt, the per-vertex function Lay uses), so a ribbon change moves both.
// TrailBatch SR-1..SR-5 lay real ribbons with TrailRibbonRules.Lay and gate this file against them.
// Engine notes: EngineNotes/SkierRibbonRules.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What a skier's move job needs of one spine's ribbon: the trail's ribbon frame, whether the spine runs against the
    /// trail's points, and whether a ribbon is drawn at all (a trail with "Snow on trails" on; never a bowl or a 1.0.x run area).</summary>
    internal struct RibbonSlice
    {
        public RibbonFrame Frame;  // TrailRibbonRules.FrameOf of the trail (its seed is the trail's entity index)
        public float TrailLenM;    // the trail's own arc length (TrailRules.Arc), m
        public int Cols;           // the ribbon grid's columns (TrailRibbonRules.Columns of the trail's widest width)
        public bool Drawn;
        public bool Bare;          // the trail draws no snow surface of its own (a natural trail): BareLift
        public bool Reversed;      // the spine runs from the trail's last point to its first

        /// <summary>The trail arc (the ribbon's "at") of spine arc <paramref name="s"/> on a spine of <paramref name="spineLenM"/>.</summary>
        public float TrailArc(float s, float spineLenM)
        {
            float u = spineLenM > 1e-3f ? math.saturate(s / spineLenM) : 0f;
            return (Reversed ? 1f - u : u) * TrailLenM;
        }

        /// <summary>The ribbon's lateral offset (positive = right of the trail's point order) of a skier <paramref name="lateralM"/> right
        /// of the spine.</summary>
        public float TrailOffset(float lateralM) => Reversed ? -lateralM : lateralM;

        /// <summary>the ribbon's lateral offset (x) and trail arc (y) of plan point <paramref name="p"/> off the spine near spine arc
        /// <paramref name="sOn"/> (its sample <paramref name="e"/>, unit tangent <paramref name="t"/>): along and across the tangent there,
        /// the arc not clamped past the trail's ends (the glide in, the lead-out).</summary>
        public float2 PlaceNear(float2 p, float2 e, float2 t, float sOn, float spineLenM)
        {
            float2 d = p - e;
            float along = math.dot(d, t), lateral = math.dot(d, new float2(t.y, -t.x));
            float scale = spineLenM > 1e-3f ? TrailLenM / spineLenM : 1f;
            return new float2(TrailOffset(lateral), TrailArc(sOn, spineLenM) + (Reversed ? -along : along) * scale);
        }
    }

    internal static class SkierRibbonRules
    {
        /// <summary>The lift ramps in over this before the spine entry (the glide from the unload point) and out over this after the
        /// spine end (the lead-out to a lift gate), m: the station and the gate stand off the ribbon.</summary>
        public const float ExitRampM = 6f;
        /// <summary>Outside the drawn outline the lift falls from the edge lift to the terrain over this, m.</summary>
        public const float OutsideFadeM = 1f;
        /// <summary>The fastest the skier's lift changes, m per simulated second: a step in the target (the "Snow on trails" toggle, a
        /// depth change, a spine rebuild, a dissolve step) becomes a slope, 0.25 m in about 0.4 s, never a one-frame jump.</summary>
        public const float MaxRateMps = 0.6f;

        /// <summary>The ribbon's interior lift over the terrain on <paramref name="depthM"/> of snow (Lay's <c>top</c>: base + depth lift +
        /// the trail's bias), m.</summary>
        public static float TopLift(float depthM, uint seed) =>
            TrailRibbonRules.BaseLiftM + math.min(TrailRibbonRules.MaxDepthLiftM, TrailRibbonRules.DepthLiftPerM * math.max(0f, depthM)) +
            TrailRibbonRules.OverlapBias(seed);

        /// <summary>The mean lift over a stretch of <paramref name="depthM"/> snow (the top times the cover share; 0 on bare ground): what
        /// the thin-snow patches average to.</summary>
        public static float CenterLift(float depthM, uint seed)
        {
            float cover = TrailRibbonRules.Cover(depthM);
            return cover > 0f ? TopLift(depthM, seed) * cover : 0f;
        }

        /// <summary>The drawn surface's lift over the terrain at a point of the trail, m: TrailRibbonRules.LiftAt on
        /// <paramref name="depthM"/> of snow; outside the drawn outline it falls to 0 over OutsideFadeM. <paramref name="offM"/>: right
        /// of the trail's point order; <paramref name="atM"/>: along the trail from its first point; <paramref name="halfM"/>: the half
        /// width there.</summary>
        public static float SurfaceLift(float depthM, float halfM, float offM, float atM, in RibbonFrame f, bool visibleJoin = true)
        {
            float cover = TrailRibbonRules.Cover(depthM);
            if (!(cover > 0f) || !(f.Show > 0f))
                return 0f;
            float lift = Vertex(TopLift(depthM, f.Seed), cover, halfM, offM, atM, f, visibleJoin, out float inside);
            return inside >= 0f ? lift : lift * math.saturate(1f + inside / OutsideFadeM);
        }

        /// <summary>The lift as the ribbon's mesh draws it, m: LiftAt at the four grid vertices around the point (rows every
        /// TrailRibbonRules.RowStepM evenly along the laid length, a joined end's extension included; <paramref name="cols"/> columns
        /// evenly across the half width here), blended bilinearly, and faded out past the drawn outline at the point itself.</summary>
        public static float MeshLift(float depthM, float halfM, float offM, float atM, in RibbonFrame f, int cols, bool visibleJoin = true)
        {
            float cover = TrailRibbonRules.Cover(depthM);
            if (!(cover > 0f) || !(f.Show > 0f))
                return 0f;
            float top = TopLift(depthM, f.Seed), laid = f.LaidM;
            if (cols < 2 || !(halfM > 1e-3f) || !(laid > 1e-3f))
                return SurfaceLift(depthM, halfM, offM, atM, f, visibleJoin);
            int rows = math.clamp((int)math.ceil(laid / TrailRibbonRules.RowStepM) + 1, 2, TrailRibbonRules.MaxRows);
            float rowStep = laid / (rows - 1), colStep = 2f * halfM / (cols - 1);
            float fk = math.clamp((atM + f.Ext0) / rowStep, 0f, rows - 1), fc = math.clamp((offM + halfM) / colStep, 0f, cols - 1);
            int k = math.min((int)fk, rows - 2), c = math.min((int)fc, cols - 2);
            float v = fk - k, u = fc - c;
            float a0 = k * rowStep - f.Ext0, a1 = a0 + rowStep, o0 = c * colStep - halfM, o1 = o0 + colStep;
            float l00 = Vertex(top, cover, halfM, o0, a0, f, visibleJoin, out _), l01 = Vertex(top, cover, halfM, o1, a0, f, visibleJoin, out _);
            float l10 = Vertex(top, cover, halfM, o0, a1, f, visibleJoin, out _), l11 = Vertex(top, cover, halfM, o1, a1, f, visibleJoin, out _);
            float lift = math.lerp(math.lerp(l00, l01, u), math.lerp(l10, l11, u), v);
            Vertex(top, cover, halfM, offM, atM, f, visibleJoin, out float inside);
            return inside >= 0f ? lift : lift * math.saturate(1f + inside / OutsideFadeM);
        }

        /// <summary>The ribbon draws snow at this point of the trail (the arguments of SurfaceLift).</summary>
        public static bool Drawn(float depthM, float halfM, float offM, float atM, in RibbonFrame f)
        {
            float cover = TrailRibbonRules.Cover(depthM);
            if (!(cover > 0f) || !(f.Show > 0f))
                return false;
            Vertex(TopLift(depthM, f.Seed), cover, halfM, offM, atM, f, true, out float inside);
            return inside > 0f;
        }

        /// <summary>LiftAt at one point, m, and how far inside the drawn outline it is (<paramref name="inside"/>, m; negative outside).
        /// <paramref name="visibleJoin"/>: at a joined end, the higher of this ribbon and the neighbor's (VisibleJoin).</summary>
        private static float Vertex(float top, float cover, float halfM, float offM, float atM, in RibbonFrame f, bool visibleJoin, out float inside)
        {
            float lift = TrailRibbonRules.LiftAt(f, top, cover, halfM, offM, atM, -1e6f, out float fShape, out float fCover);
            inside = math.min(fShape, fCover);
            if (!visibleJoin)
                return lift;
            if (f.End0.Joined)
                lift = VisibleJoin(lift, -atM, offM, f.End0, ref inside);
            if (f.End1.Joined)
                lift = VisibleJoin(lift, atM - f.LenM, offM, f.End1, ref inside);
            return lift;
        }

        /// <summary>The lift on a trail that draws no snow surface of its own (RibbonSlice.Bare: a natural trail on the game's snow), m:
        /// 0, but inside a joined neighbor's drawn area the neighbor's surface (VisibleJoin). <paramref name="offM"/>, <paramref name="atM"/>
        /// as in SurfaceLift.</summary>
        public static float BareLift(float offM, float atM, in RibbonFrame f)
        {
            float lift = 0f, inside = -1f;
            if (f.End0.Joined)
                lift = VisibleJoin(lift, -atM, offM, f.End0, ref inside);
            if (f.End1.Joined)
                lift = VisibleJoin(lift, atM - f.LenM, offM, f.End1, ref inside);
            return lift;
        }

        /// <summary>The higher of this ribbon's lift and its neighbor's at a joined end: the neighbor's surface rises from its edge lift
        /// at its drawn wall (the mean wall inset in) to <see cref="RibbonEnd.NeighborNowM"/> over FeatherM. Inside the neighbor's drawn
        /// area the point counts as drawn (a yielding end lies under the neighbor there).</summary>
        public static float VisibleJoin(float lift, float xM, float offM, in RibbonEnd e, ref float inside)
        {
            if (!(e.NeighborNowM > 0f))
                return lift;
            float insideN = e.NeighborHalfM - math.abs(e.NeighborS0 + e.NeighborPerX * xM + e.NeighborPerOff * offM) -
                            0.5f * (TrailRibbonRules.WallInsetMinM + TrailRibbonRules.WallInsetMaxM);
            if (insideN < 0f)
                return lift;
            inside = math.max(inside, insideN);
            float t = math.saturate(insideN / TrailRibbonRules.FeatherM);
            float n = TrailRibbonRules.EdgeLiftM + (e.NeighborNowM - TrailRibbonRules.EdgeLiftM) * t * t * (3f - 2f * t);
            return math.max(lift, n);
        }

        /// <summary>the drawn surface's lift where the skier glides off the spine (the glide in from the unload point, the
        /// lead-out), m, at its own plan point (<paramref name="offM"/>, <paramref name="atM"/> may lie past the trail's ends): MeshLift,
        /// never under EdgeLiftM inside the drawn outline (the ribbon's edge stands that high wherever it draws; the ExitRampM ramp alone
        /// sank the board into the drawn surface at a top unload), and the stations' keep-clear as the ribbon lays it:
        /// nothing drawn within the radius (<paramref name="keepDistM"/> &lt; 0: the terrain), the lift down to EdgeLiftM over
        /// KeepClearPadM past the rim. <paramref name="keepDistM"/>: the distance to the nearest station's keep-clear rim, m (a large
        /// value for none).</summary>
        public static float GlideLift(float depthM, float halfM, float offM, float atM, in RibbonFrame f, int cols, float keepDistM)
        {
            float cover = TrailRibbonRules.Cover(depthM);
            if (keepDistM < 0f || !(cover > 0f) || !(f.Show > 0f))
                return 0f;
            float mesh = MeshLift(depthM, halfM, offM, atM, f, cols);
            Vertex(TopLift(depthM, f.Seed), cover, halfM, offM, atM, f, true, out float inside);
            float keep = math.saturate(keepDistM / TrailRibbonRules.KeepClearPadM);
            if (inside >= 0f)
                return math.max(TrailRibbonRules.EdgeLiftM, TrailRibbonRules.EdgeLiftM + (mesh - TrailRibbonRules.EdgeLiftM) * keep);
            return mesh * keep;
        }

        /// <summary>How much of the on-trail lift applies at path arc <paramref name="s"/>: 1 on the spine part, ramping to 0 over
        /// ExitRampM before the entry (the glide from the unload point) and after the end (the lead-out).</summary>
        public static float PathShare(float s, float sStart, float sEnd)
        {
            if (s < sStart)
                return math.saturate(1f - (sStart - s) / ExitRampM);
            if (s > sEnd)
                return math.saturate(1f - (s - sEnd) / ExitRampM);
            return 1f;
        }

        /// <summary><paramref name="current"/> moved toward <paramref name="target"/> by at most <paramref name="maxStep"/> (m).</summary>
        public static float Approach(float current, float target, float maxStep) =>
            current + math.clamp(target - current, -math.max(0f, maxStep), math.max(0f, maxStep));
    }
}
