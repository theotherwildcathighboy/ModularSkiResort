// SkiRiderComposeSystem (1.1 L1): the drawn pose of our riders, re-composed after vanilla's RelativeObjectSystem.
//
// Why: L1 step 2 measured riders drawn one frame behind their chairs at sim speed 8 in some frames (0.6 m, one frame of chair travel)
// and exactly 0 at speed 1. RelativeObjectSystem (Rendering, SystemOrder.cs:701, decompile 1.7.0f1) composes a seated rider's
// InterpolatedTransform from its vehicle's InterpolatedTransform x Relative (RelativeObjectSystem.cs:145-170) while the rider is
// NearCamera. This system runs right after it and writes the same composition from the chair's final drawn pose of this frame, so a rider
// never draws behind its seat. Riders not drawn (CullingInfo.m_CullingIndex == 0) are skipped: nobody sees their stale pose, and the
// game's own culling copies the chair's bounds to the rider every frame (PreCullingSystem.RelativeCullingJob).
//
// Cost: one job over the riders of SkiRiderSystem and the skiers of SkiCarrierSystem (1.1 S1a) (a list copied each frame, ~500-1,500
// entries), work only on drawn riders. No sync point:
// the job chains on Dependency. Diagnostics: the largest correction of the last measured frame (DevRead "composeMax"), so a field test
// can tell a real draw-time lag (> 0) from a measuring artifact (0).

using Game;
using Game.Objects;
using Game.Rendering;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public partial class SkiRiderComposeSystem : GameSystemBase
    {
        private SkiRiderSystem m_RiderSystem;
        private SkiCarrierSystem m_CarrierSystem;   // 1.1 S1a: the skiers on ski carriers, same pass
        private NativeList<Entity> m_Bodies;
        private NativeList<Entity> m_Vehicles;
        private NativeArray<float> m_Diag;      // [0] largest correction (m) of the last job, [1] riders corrected, [2] riders drawn
        private JobHandle m_Last;
        private float m_MaxSeen;                // since the last DevDiag
        private int m_Frames, m_FramesCorrected;

        private struct ComposeJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Bodies;
            [ReadOnly] public NativeArray<Entity> Vehicles;
            [ReadOnly] public ComponentLookup<Relative> Relatives;
            [ReadOnly] public ComponentLookup<CullingInfo> Culling;
            public ComponentLookup<InterpolatedTransform> Interpolated;
            public NativeArray<float> Diag;

            public void Execute()
            {
                float max = 0f;
                int fixedCount = 0, drawn = 0;
                for (int i = 0; i < Bodies.Length; i++)
                {
                    Entity b = Bodies[i], v = Vehicles[i];
                    if (!Culling.TryGetComponent(b, out CullingInfo ci) || ci.m_CullingIndex == 0)
                        continue;
                    if (!Interpolated.TryGetComponent(v, out InterpolatedTransform parent) || !Relatives.TryGetComponent(b, out Relative rel) ||
                        !Interpolated.TryGetComponent(b, out InterpolatedTransform current))
                        continue;
                    drawn++;
                    Transform composed = ObjectUtils.LocalToWorld(parent.ToTransform(), rel.ToTransform());
                    float d = math.distance(current.m_Position, composed.m_Position);
                    if (d <= 0.001f)
                        continue;
                    max = math.max(max, d);
                    fixedCount++;
                    current.m_Position = composed.m_Position;
                    current.m_Rotation = composed.m_Rotation;
                    Interpolated[b] = current;   // the flags stay
                }
                Diag[0] = max;
                Diag[1] = fixedCount;
                Diag[2] = drawn;
            }
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_RiderSystem = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_CarrierSystem = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
            m_Bodies = new NativeList<Entity>(512, Allocator.Persistent);
            m_Vehicles = new NativeList<Entity>(512, Allocator.Persistent);
            m_Diag = new NativeArray<float>(3, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiRiderComposeSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Last.Complete();
            m_Bodies.Dispose();
            m_Vehicles.Dispose();
            m_Diag.Dispose();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            m_Last.Complete();   // the lists are rewritten below (the job of the last frame is long done)
            if (m_Diag[2] > 0)
            {
                m_MaxSeen = math.max(m_MaxSeen, m_Diag[0]);
                m_Frames++;
                if (m_Diag[1] > 0)
                    m_FramesCorrected++;
                m_Diag[2] = 0;
            }
            m_Bodies.Clear();
            m_Vehicles.Clear();
            m_RiderSystem.CopySeated(m_Bodies, m_Vehicles);
            m_CarrierSystem.CopySeated(m_Bodies, m_Vehicles);
            if (m_Bodies.Length == 0)
                return;
            var job = new ComposeJob
            {
                Bodies = m_Bodies.AsArray(),
                Vehicles = m_Vehicles.AsArray(),
                Relatives = GetComponentLookup<Relative>(true),
                Culling = GetComponentLookup<CullingInfo>(true),
                Interpolated = GetComponentLookup<InterpolatedTransform>(false),
                Diag = m_Diag,
            };
            m_Last = job.Schedule(Dependency);
            Dependency = m_Last;
        }

        /// <summary>Dev (DevRead): since the last call, the largest correction (m), frames with drawn riders and frames with a correction.
        /// Resets.</summary>
        internal void DevDiag(out float max, out int frames, out int framesCorrected)
        {
            max = m_MaxSeen;
            frames = m_Frames;
            framesCorrected = m_FramesCorrected;
            m_MaxSeen = 0f;
            m_Frames = m_FramesCorrected = 0;
        }
    }
}
