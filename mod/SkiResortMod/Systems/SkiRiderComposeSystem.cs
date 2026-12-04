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
//
// The stance (DECISIONS 718; SkiStance.cs has the citations): a second job over the drawn skiers. A skier whose RidePassengerAnimation
// activity is the skier activity (Squats) and whose Body0 is its Idle clip gets the clip time pinned (m_MovementSpeed.x = 1, m_Time.x =
// t x length: the passenger path then adds 0 to the time) and the Body0I blend. A boarder (the relabeled glide activity) gets the pin only.
// The write shapes the next frame: RelativeObjectSystem queued this frame already (RelativeObjectSystem.cs:373, decompile 1.7.0f1).

using System.Collections.Generic;
using Game;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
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

        // the stance
        private PrefabSystem m_Prefabs;
        private EntityQuery m_Humans;
        private NativeParallelHashMap<Entity, SkiStance.StyleClips> m_StyleMap;
        private int m_StyleVersion = -1;
        private NativeArray<int> m_PoseDiag;    // [0] Animated entries pinned in the last job, [1] skiers + boarders of the stance drawn

        private struct PoseJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Bodies;
            public int Start;
            public byte Activity, BoardActivity;
            public float PinT, MixW, BoardPinT, BoardMixW;
            [ReadOnly] public NativeParallelHashMap<Entity, SkiStance.StyleClips> Styles;
            [ReadOnly] public ComponentLookup<CullingInfo> Culling;
            [ReadOnly] public ComponentLookup<RidePassengerAnimation> Rides;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public BufferLookup<CharacterElement> Characters;
            [ReadOnly] public BufferLookup<MeshGroup> MeshGroups;
            public BufferLookup<Animated> Animateds;
            public NativeArray<int> Diag;

            public void Execute()
            {
                int pinned = 0, seen = 0;
                for (int i = Start; i < Bodies.Length; i++)
                {
                    Entity b = Bodies[i];
                    if (!Culling.TryGetComponent(b, out CullingInfo ci) || ci.m_CullingIndex == 0)
                        continue;
                    if (!Rides.TryGetComponent(b, out RidePassengerAnimation ride))
                        continue;
                    bool board = BoardActivity != 0 && ride.m_Activity == BoardActivity;
                    if (!board && ride.m_Activity != Activity)
                        continue;
                    if (!Animateds.TryGetBuffer(b, out DynamicBuffer<Animated> anims) || !Prefabs.TryGetComponent(b, out PrefabRef pr) ||
                        !Characters.TryGetBuffer(pr.m_Prefab, out DynamicBuffer<CharacterElement> chars))
                        continue;
                    seen++;
                    MeshGroups.TryGetBuffer(b, out DynamicBuffer<MeshGroup> groups);
                    for (int k = 0; k < anims.Length; k++)
                    {
                        Animated a = anims[k];
                        int sub = groups.IsCreated && k < groups.Length ? groups[k].m_SubMeshGroup : 0;
                        if (sub >= chars.Length || !Styles.TryGetValue(chars[sub].m_Style, out SkiStance.StyleClips sc))
                            continue;
                        short clip = board ? sc.Board : sc.Clip;
                        // only once vanilla has settled on the clip: no transition in flight
                        if (clip < 0 || a.m_ClipIndexBody0 != clip || a.m_ClipIndexBody1 != -1)
                            continue;
                        if (board)
                        {
                            // the carrier clip pinned, the look from the blend clip (DECISIONS 734: Vehicle_Scooter01Stopped at w 1)
                            if (BoardPinT >= 0f)
                            {
                                a.m_MovementSpeed.x = 1f;
                                a.m_Time.x = BoardPinT * sc.BoardLength;
                            }
                            if (BoardMixW > 0f && sc.BoardMix >= 0)
                            {
                                a.m_ClipIndexBody0I = sc.BoardMix;
                                a.m_Interpolation = BoardMixW;
                            }
                            anims[k] = a;
                            pinned++;
                            continue;
                        }
                        if (PinT >= 0f)
                        {
                            a.m_MovementSpeed.x = 1f;
                            a.m_Time.x = PinT * sc.Length;
                        }
                        if (MixW > 0f && sc.Mix >= 0)
                        {
                            a.m_ClipIndexBody0I = sc.Mix;
                            a.m_Interpolation = MixW;
                        }
                        anims[k] = a;
                        pinned++;
                    }
                }
                Diag[0] = pinned;
                Diag[1] = seen;
            }
        }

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
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Humans = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<HumanData>(), ComponentType.ReadOnly<CharacterElement>());
            m_StyleMap = new NativeParallelHashMap<Entity, SkiStance.StyleClips>(8, Allocator.Persistent);
            m_PoseDiag = new NativeArray<int>(2, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiRiderComposeSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Last.Complete();
            m_Bodies.Dispose();
            m_Vehicles.Dispose();
            m_Diag.Dispose();
            m_StyleMap.Dispose();
            m_PoseDiag.Dispose();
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
            int skierStart = m_Bodies.Length;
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
            if (SkiStance.Pinning && skierStart < m_Bodies.Length)
            {
                if (m_StyleVersion != SkiStance.Version)
                {
                    m_StyleVersion = SkiStance.Version;
                    List<Entity> styles = SkiStance.HumanStyles(EntityManager, m_Humans);
                    SkiStance.BuildStyleMap(EntityManager, m_Prefabs, styles, m_StyleMap, null);
                }
                var pose = new PoseJob
                {
                    Bodies = m_Bodies.AsArray(),
                    Start = skierStart,
                    Activity = SkiStance.Activity,
                    BoardActivity = SkiStance.BoardActivity,
                    PinT = SkiStance.PinT,
                    MixW = SkiStance.MixW,
                    BoardPinT = SkiStance.BoardPinT,
                    BoardMixW = SkiStance.BoardMixW,
                    Styles = m_StyleMap,
                    Culling = GetComponentLookup<CullingInfo>(true),
                    Rides = GetComponentLookup<RidePassengerAnimation>(true),
                    Prefabs = GetComponentLookup<PrefabRef>(true),
                    Characters = GetBufferLookup<CharacterElement>(true),
                    MeshGroups = GetBufferLookup<MeshGroup>(true),
                    Animateds = GetBufferLookup<Animated>(false),
                    Diag = m_PoseDiag,
                };
                m_Last = pose.Schedule(m_Last);
            }
            Dependency = m_Last;
        }

        /// <summary>Dev (bridge op skier "pose"): Animated entries pinned in the last pose job and skiers + boarders of the stance drawn.</summary>
        public string DevPoseDiag()
        {
            m_Last.Complete();
            return "{\"pinned\":" + m_PoseDiag[0] + ",\"drawn\":" + m_PoseDiag[1] + ",\"pinning\":" + (SkiStance.Pinning ? "true" : "false") + "}";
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
