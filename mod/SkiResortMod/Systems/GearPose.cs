// GearPose: the pose write of the never-saved moving objects (a ski carrier, its skis or board and poles, a rider's gear on a chair or in
// a lift line) inside the carrier and rider gear pose jobs. Burst-safe: the jobs pass their own lookups, so their safety attributes stay
// on their fields.

using Colossal.Mathematics;
using Game.Objects;
using Game.Rendering;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    internal static class GearPose
    {
        /// <summary>Transform and InterpolatedTransform at pos / rot, and the culling bounds of <paramref name="localBounds"/> there. An
        /// entity without a Transform (Null, gone) is skipped.</summary>
        public static void Write(ref ComponentLookup<Transform> transforms, ref ComponentLookup<InterpolatedTransform> interpolated,
            ref ComponentLookup<CullingInfo> culling, Bounds3 localBounds, Entity e, float3 pos, quaternion rot)
        {
            if (e == Entity.Null || !transforms.HasComponent(e))
                return;
            var t = new Transform(pos, rot);
            transforms[e] = t;
            if (interpolated.HasComponent(e))
                interpolated[e] = new InterpolatedTransform(t);
            if (culling.TryGetComponent(e, out CullingInfo ci))
            {
                ci.m_Bounds = ObjectUtils.CalculateBounds(pos, rot, localBounds);
                culling[e] = ci;
            }
        }
    }
}
