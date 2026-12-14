// The skier spine of a 1.0.x run area (an old run before its conversion): the outline's centerline (GroomerCenterline), the full widths
// and the downhill order. Pure, no state, safe on any thread: SkiCarrierSystem builds it on a worker, because the centerline is O(n^2)
// in the outline's nodes and the first frames after a load build every run.
// Pure: System, Unity.Mathematics, GroomerCenterline.cs, SkiCarrierRules.cs. Linked into tests/LiftBatch (SC-18).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One area's spine points in skiing order and their full widths, or null points and the reason.</summary>
    public sealed class SkiAreaSpine
    {
        public float2[] Points;
        public float[] Widths;
        public GroomerPathFail Fail;

        /// <summary>The spine of <paramref name="outline"/> (read only, never written) whose top end is nearest <paramref name="topXZ"/>.</summary>
        public static SkiAreaSpine Of(float2[] outline, float2 topXZ)
        {
            var spine = new SkiAreaSpine();
            GroomerPath path = GroomerCenterline.Build(outline, out spine.Fail);
            if (path == null || path.Points == null || path.Points.Length < 2)
                return spine;
            float2[] pts = (float2[])path.Points.Clone();
            float[] w = SkiCarrierRules.WidthsFromOutline(pts, outline);
            SkiCarrierRules.OrientDownhill(pts, w, topXZ);
            spine.Points = pts;
            spine.Widths = w;
            return spine;
        }
    }
}
