// SkierRibbonRules - where a skier's skis or board stand on a trail: on the drawn trail ribbon (TrailRibbonRules), not on the bare
// terrain under it (on the terrain the gear sat 0.07-0.24 m under the ribbon). Pure (Unity.Mathematics + TrailRibbonRules'
// public constants and noise), Burst-callable: SkiCarrierSystem's MoveJob adds the lift to the terrain height.
// The lift copies the ribbon's per-vertex formula (TrailRibbonRules.Lay, TrailRibbonRules.cs:193-240):
//   lift = EdgeLiftM + (top - EdgeLiftM) * Smooth(wallT) * Smooth(endT), top = BaseLiftM + depth lift + OverlapBias(seed),
//   wallT = min(half - |off| - WallInset, EndCap) / FeatherM, endT = (end distance - EndInset) / EndTaperM.
// Not copied (the skier stands at the formula's value there): the thin-snow patches (PatchNoise reads a managed quantile table, not
// Burst-safe: CenterLift takes the cover share instead), the keep-clear points (guns, masts, stations), a slide's bed, and the drape's
// sag raise over convex bumps (RibbonSagJob, up to SagMaxM). The ribbon's seed is its trail's entity index (TrailRibbonSystem.cs:619).
// MeshLift blends the formula at the four grid vertices around the skier (rows every RowStepM, Columns of the widest width), as the
// mesh draws it: the smooth formula alone floats the skis up to 0.06 m over the drawn chords of the wall feather and the round ends.
// TrailBatch SR-1..SR-4 lay real ribbons with TrailRibbonRules.Lay and gate this file against them, so a ribbon rewrite that moves the
// surface fails there first.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What a skier's move job needs of one spine's ribbon: the trail's seed and length, whether the spine runs against the
    /// trail's points, and whether a ribbon is drawn at all (a trail with "Snow on trails" on; never a bowl or a 1.0.x run area).</summary>
    internal struct RibbonSlice
    {
        public uint Seed;          // TrailRibbonRules' seed of the trail: its entity index
        public float TrailLenM;    // the trail's own arc length (TrailRules.Arc), m
        public int Cols;           // the ribbon grid's columns (TrailRibbonRules.Columns of the trail's widest width)
        public float2 EndHalfM;    // the trail's half width at its first (x) and last (y) point: the round ends' radii
        public bool Drawn;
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
    }

    internal static class SkierRibbonRules
    {
        /// <summary>The lift ramps in over this before the spine entry (the glide from the unload point) and out over this after the
        /// spine end (the lead-out to a lift gate), m: the station and the gate stand off the ribbon.</summary>
        public const float ExitRampM = 6f;
        /// <summary>Outside the drawn outline the lift falls from the edge lift to the terrain over this, m.</summary>
        public const float OutsideFadeM = 1f;
        /// <summary>The fastest the skier's lift changes, m per simulated second: a step in the target (the "Snow on trails" toggle, a
        /// depth change, a spine rebuild) becomes a slope, 0.25 m in about 0.4 s, never a one-frame jump.</summary>
        public const float MaxRateMps = 0.6f;

        /// <summary>The ribbon's interior lift over the terrain on a segment of <paramref name="depthM"/> snow, before the wall and end
        /// feather (TrailRibbonRules.Lay's <c>top</c>), m. 0 where nothing draws (TrailRibbonRules.Cover 0: bare). Thin snow draws patches
        /// over a cover share of the area (Cover between 0 and 1): the skier stands at that share of the top.</summary>
        public static float CenterLift(float depthM, uint seed)
        {
            float cover = TrailRibbonRules.Cover(depthM);
            if (!(cover > 0f))
                return 0f;
            float top = TrailRibbonRules.BaseLiftM + math.min(TrailRibbonRules.MaxDepthLiftM, TrailRibbonRules.DepthLiftPerM * math.max(0f, depthM)) +
                        TrailRibbonRules.OverlapBias(seed);
            return top * cover;
        }

        /// <summary>The drawn surface's lift over the terrain at a point of the trail, m: <paramref name="center"/> (CenterLift) feathered
        /// at the walls and the ends as TrailRibbonRules.Lay feathers it, with the same noise insets; outside the drawn outline it falls to 0
        /// over OutsideFadeM. <paramref name="offM"/>: right of the trail's point order; <paramref name="atM"/>: along the trail from its
        /// first point; <paramref name="lenM"/>: the trail's length; <paramref name="halfM"/>: the half width there.</summary>
        public static float SurfaceLift(float center, float halfM, float offM, float atM, float lenM, uint seed, float2 endHalfM = default)
        {
            if (!(center > 0f))
                return 0f;
            float lift = VertexLift(center, halfM, offM, atM, lenM, seed, endHalfM, out float inside);
            return inside >= 0f ? lift : lift * math.saturate(1f + inside / OutsideFadeM);
        }

        /// <summary>The lift as the ribbon's mesh draws it, m: SurfaceLift's formula at the four grid vertices around the point (rows every
        /// TrailRibbonRules.RowStepM evenly along the trail, <paramref name="cols"/> columns evenly across the half width here), blended
        /// bilinearly. The mesh draws the wall feather and the end taper as straight pieces between vertices, up to 0.06 m under the smooth
        /// formula; standing on the formula would float the skis that much over the drawn snow there.</summary>
        public static float MeshLift(float center, float halfM, float offM, float atM, float lenM, uint seed, int cols, float2 endHalfM = default)
        {
            if (!(center > 0f))
                return 0f;
            if (cols < 2 || !(halfM > 1e-3f) || !(lenM > 1e-3f))
                return SurfaceLift(center, halfM, offM, atM, lenM, seed, endHalfM);
            int rows = math.clamp((int)math.ceil(lenM / TrailRibbonRules.RowStepM) + 1, 2, TrailRibbonRules.MaxRows);
            float rowStep = lenM / (rows - 1), colStep = 2f * halfM / (cols - 1);
            float fk = math.clamp(atM / rowStep, 0f, rows - 1), fc = math.clamp((offM + halfM) / colStep, 0f, cols - 1);
            int k = math.min((int)fk, rows - 2), c = math.min((int)fc, cols - 2);
            float v = fk - k, u = fc - c;
            float a0 = k * rowStep, a1 = a0 + rowStep, o0 = c * colStep - halfM, o1 = o0 + colStep;
            float l00 = VertexLift(center, halfM, o0, a0, lenM, seed, endHalfM, out _), l01 = VertexLift(center, halfM, o1, a0, lenM, seed, endHalfM, out _);
            float l10 = VertexLift(center, halfM, o0, a1, lenM, seed, endHalfM, out _), l11 = VertexLift(center, halfM, o1, a1, lenM, seed, endHalfM, out _);
            float lift = math.lerp(math.lerp(l00, l01, u), math.lerp(l10, l11, u), v);
            VertexLift(center, halfM, offM, atM, lenM, seed, endHalfM, out float inside);
            return inside >= 0f ? lift : lift * math.saturate(1f + inside / OutsideFadeM);
        }

        /// <summary>TrailRibbonRules.Lay's lift at one point (its per-vertex formula), m, and how far inside the drawn outline the point
        /// is (<paramref name="inside"/>, m; negative outside).</summary>
        private static float VertexLift(float center, float halfM, float offM, float atM, float lenM, uint seed, float2 endHalfM, out float inside)
        {
            float inset = TrailRibbonRules.WallInset(atM, offM < 0f ? 0 : 1, seed, halfM);
            float fWall = halfM - math.abs(offM) - inset;
            float endD = math.min(atM, lenM - atM);
            int end = atM < 0.5f * lenM ? 0 : 1;
            float fEnd = endD - TrailRibbonRules.EndInset(offM, end, seed, lenM);
            // the round end (the brush's half circle), as Lay's fCap: its radius from the end's half width (unknown: the half width here)
            float endHalf = end == 0 ? endHalfM.x : endHalfM.y;
            float capHalf = endHalf > 0f ? endHalf : halfM;
            float cap = TrailRibbonRules.EndCapRadius(capHalf, lenM);
            float fShape = math.min(fWall, TrailRibbonRules.EndCap(endD, offM, cap, end, seed, lenM, inset, cap < capHalf - 1e-3f));
            float edge = math.min(TrailRibbonRules.EdgeLiftM, center);
            float wallT = math.saturate(fShape / TrailRibbonRules.FeatherM), endT = math.saturate(fEnd / TrailRibbonRules.EndTaperM);
            inside = math.min(fShape, fEnd);
            return edge + (center - edge) * math.smoothstep(0f, 1f, wallT) * math.smoothstep(0f, 1f, endT);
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
