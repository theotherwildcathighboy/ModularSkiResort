// SkiRiderComposeSystem: the drawn pose of our riders, re-composed after vanilla's RelativeObjectSystem.
//
// Why: riders were drawn one frame behind their chairs at sim speed 8 in some frames (0.6 m, one frame of chair travel)
// and exactly 0 at speed 1. RelativeObjectSystem (Rendering, SystemOrder.cs:701, decompile 1.7.0f1) composes a seated rider's
// InterpolatedTransform from its vehicle's InterpolatedTransform x Relative (RelativeObjectSystem.cs:145-170) while the rider is
// NearCamera. This system runs right after it and writes the same composition from the chair's final drawn pose of this frame, so a rider
// never draws behind its seat. Riders not drawn (CullingInfo.m_CullingIndex == 0) are skipped: nobody sees their stale pose, and the
// game's own culling copies the chair's bounds to the rider every frame (PreCullingSystem.RelativeCullingJob).
//
// Cost: one job over the riders of SkiRiderSystem and the skiers of SkiCarrierSystem (a list copied each frame, ~500-1,500
// entries), work only on drawn riders. No sync point:
// the job chains on Dependency. Diagnostics: the largest correction of the last measured frame (DevRead "composeMax"), so a field test
// can tell a real draw-time lag (> 0) from a measuring artifact (0).
//
// The stance: a second job over the drawn skiers. A skier whose RidePassengerAnimation activity is the skier activity (Squats) and whose
// Body0 is its Idle clip gets the clip time of its body (SkiPoseRules; m_MovementSpeed.x = 1: the passenger path then adds 0 to the time)
// and the Body0I blend. A boarder (the relabeled glide activity) plays its blend clip. The write shapes the next frame:
// RelativeObjectSystem queued this frame already (RelativeObjectSystem.cs:373, decompile 1.7.0f1).

using System;
using System.Collections.Generic;
using Game;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public partial class SkiRiderComposeSystem : GameSystemBase
    {
        private SkiRiderSystem m_RiderSystem;
        private SkiCarrierSystem m_CarrierSystem;   // the skiers on ski carriers, same pass
        private NativeList<Entity> m_Bodies;
        private NativeList<Entity> m_Vehicles;
        private NativeList<Entity> m_BarBoards;  // the boards of the boarders on T-bars, the last of the riders in m_Bodies
        private SkiRiderGearSystem m_Gear;
        private NativeList<SkierLook> m_Looks;  // the skiers' bodies, parallel to m_Bodies from the first skier on
        private NativeArray<float> m_Diag;      // [0] largest correction (m) of the last job, [1] riders corrected, [2] riders drawn
        private JobHandle m_Last;
        private float m_MaxSeen;                // since the last DevDiag
        private int m_Frames, m_FramesCorrected;

        // the stance
        private PrefabSystem m_Prefabs;
        private EntityQuery m_Humans;
        private NativeParallelHashMap<Entity, SkiStance.StyleClips> m_StyleMap;
        private int m_StyleVersion = -1;
        private NativeArray<int> m_PoseDiag;    // [0] Animated entries pinned in the last job, [1] skiers + boarders of the stance drawn,
                                                // [2] walk entries set, [3] boot walkers drawn

        // the boot walk
        private NativeList<Entity> m_WalkBodies;
        private NativeList<float> m_Walked;
        private NativeParallelHashMap<Entity, WalkClip> m_WalkClips;
        private int m_WalkVersion = -1;
        private string m_WalkClipLine = "-";

        [BurstCompile]
        private struct PoseJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Bodies;
            [ReadOnly] public NativeArray<SkierLook> Looks;   // parallel to Bodies from LookStart on; the riders past its end hold the still frame
            public int Start, LookStart;   // from Start to LookStart: the boarders on T-bars, in the held frame
            public bool Working;       // the bodies work (SkiStance.Working): the time comes from Looks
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
                    SkierLook look = Working && i >= LookStart && i - LookStart < Looks.Length ? Looks[i - LookStart] : default;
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
                            // the carrier clip pinned, the look from the blend clip
                            if (BoardPinT >= 0f)
                            {
                                a.m_MovementSpeed.x = 1f;
                                a.m_Time.x = look.T > 0f ? look.T : BoardPinT * sc.BoardLength;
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
                        if (look.T > 0f)
                        {
                            short other = look.Clip == SkiPoseRules.ClipIdle ? sc.Idle : look.Clip == SkiPoseRules.ClipSit ? sc.Sit : look.Clip == SkiPoseRules.ClipCheer ? sc.Cheer : (short)-1;
                            a.m_MovementSpeed.x = 1f;
                            // without the second clip its time would play the squat
                            a.m_Time.x = look.W > 0f && other < 0 ? SkiPoseRules.StandFrame / SkiPoseRules.Fps : look.T;
                            a.m_ClipIndexBody0I = look.W > 0f ? other : (short)-1;
                            a.m_Interpolation = look.W > 0f && other >= 0 ? look.W : 0f;
                        }
                        else if (PinT >= 0f)
                        {
                            // the stance variant of this body (RiderGearRules.StanceVariant): a frame either way, the poles follow its hands
                            float pin = math.saturate(PinT + RiderGearRules.StancePinOffset(RiderGearRules.StanceVariant(b.Index, b.Version)));
                            a.m_MovementSpeed.x = 1f;
                            a.m_Time.x = pin * sc.Length;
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

        /// <summary>A style's walk clip (Body, Move, Walking, no prop, the first variation) and its stride speed (m/s of root
        /// motion).</summary>
        internal struct WalkClip
        {
            public short Clip;
            public float Stride;
        }

        /// <summary>The boot walk (SkiCarrierSystem.BootWalk.cs): a drawn walker stands on its carrier (Standing, the carrier prop's idle
        /// clip as Body0); once vanilla settled that clip (no transition in flight) Body0I becomes the style's walk clip at w 1 (route 1b
        /// of SkiStance: the boarders' look slot) and the time is pinned to the walked distance over the clip's stride speed, so the steps
        /// match the ground. instantReset (a near-camera transition) clears Body0I for one frame, as for the skiers.</summary>
        [BurstCompile]
        private struct WalkJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Bodies;
            [ReadOnly] public NativeArray<float> WalkedM;
            public byte Standing;
            [ReadOnly] public NativeParallelHashMap<Entity, WalkClip> Clips;
            [ReadOnly] public ComponentLookup<CullingInfo> Culling;
            [ReadOnly] public ComponentLookup<RidePassengerAnimation> Rides;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public BufferLookup<CharacterElement> Characters;
            [ReadOnly] public BufferLookup<MeshGroup> MeshGroups;
            public BufferLookup<Animated> Animateds;
            public NativeArray<int> Diag;

            public void Execute()
            {
                int set = 0, seen = 0;
                for (int i = 0; i < Bodies.Length; i++)
                {
                    Entity b = Bodies[i];
                    if (!Culling.TryGetComponent(b, out CullingInfo ci) || ci.m_CullingIndex == 0)
                        continue;
                    if (!Rides.TryGetComponent(b, out RidePassengerAnimation ride) || ride.m_Activity != Standing)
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
                        if (sub >= chars.Length || !Clips.TryGetValue(chars[sub].m_Style, out WalkClip w) || w.Clip < 0)
                            continue;
                        if (a.m_ClipIndexBody0 < 0 || a.m_ClipIndexBody1 != -1)
                            continue;
                        a.m_ClipIndexBody0I = w.Clip;
                        a.m_Interpolation = 1f;
                        a.m_MovementSpeed.x = 1f;
                        a.m_Time.x = WalkedM[i] / w.Stride;
                        anims[k] = a;
                        set++;
                    }
                }
                Diag[2] = set;
                Diag[3] = seen;
            }
        }

        /// <summary>The riders in custody who came on foot: the walk blend of their boot walk ends, and they stand idle
        /// (BootWalkRules.WalkLeft). Without this they hold the last step of the walk for the whole line.</summary>
        [BurstCompile]
        private struct StandJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Bodies;
            public int Count;
            public byte Standing;
            [ReadOnly] public NativeParallelHashMap<Entity, WalkClip> Clips;
            [ReadOnly] public ComponentLookup<CullingInfo> Culling;
            [ReadOnly] public ComponentLookup<RidePassengerAnimation> Rides;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public BufferLookup<CharacterElement> Characters;
            [ReadOnly] public BufferLookup<MeshGroup> MeshGroups;
            public BufferLookup<Animated> Animateds;

            public void Execute()
            {
                for (int i = 0; i < Count; i++)
                {
                    Entity b = Bodies[i];
                    if (!Culling.TryGetComponent(b, out CullingInfo ci) || ci.m_CullingIndex == 0)
                        continue;
                    if (!Rides.TryGetComponent(b, out RidePassengerAnimation ride) || ride.m_Activity != Standing)
                        continue;
                    if (!Animateds.TryGetBuffer(b, out DynamicBuffer<Animated> anims) || !Prefabs.TryGetComponent(b, out PrefabRef pr) ||
                        !Characters.TryGetBuffer(pr.m_Prefab, out DynamicBuffer<CharacterElement> chars))
                        continue;
                    MeshGroups.TryGetBuffer(b, out DynamicBuffer<MeshGroup> groups);
                    for (int k = 0; k < anims.Length; k++)
                    {
                        Animated a = anims[k];
                        int sub = groups.IsCreated && k < groups.Length ? groups[k].m_SubMeshGroup : 0;
                        if (sub >= chars.Length || !Clips.TryGetValue(chars[sub].m_Style, out WalkClip w) ||
                            !BootWalkRules.WalkLeft(a.m_ClipIndexBody0, a.m_ClipIndexBody1, a.m_ClipIndexBody0I, w.Clip))
                            continue;
                        a.m_ClipIndexBody0I = -1;
                        a.m_Interpolation = 0f;
                        a.m_MovementSpeed.x = 0f;   // an idle clip: its time runs by itself again
                        anims[k] = a;
                    }
                }
            }
        }

        [BurstCompile]
        private struct ComposeJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Bodies;
            [ReadOnly] public NativeArray<Entity> Vehicles;
            [ReadOnly] public NativeArray<Entity> BarBoards;   // the boards of the boarders on T-bars, their bodies from BarStart on
            public int BarStart;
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
                    bool leans = i >= BarStart && i - BarStart < BarBoards.Length;
                    if (leans && Interpolated.TryGetComponent(BarBoards[i - BarStart], out InterpolatedTransform board))
                        composed.m_Rotation = RiderGearRules.BarBoardRotation(composed.m_Rotation, board.m_Rotation, math.mul(parent.m_Rotation, new float3(0f, 0f, 1f)));
                    else if (d <= 0.001f)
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
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<Relative>(isReadOnly: true);
            GetComponentLookup<CullingInfo>(isReadOnly: true);
            GetComponentLookup<InterpolatedTransform>(isReadOnly: false);
            GetComponentLookup<RidePassengerAnimation>(isReadOnly: true);
            GetComponentLookup<PrefabRef>(isReadOnly: true);
            GetBufferLookup<MeshGroup>(isReadOnly: true);
            GetBufferLookup<Animated>(isReadOnly: false);
            m_RiderSystem = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_CarrierSystem = World.GetOrCreateSystemManaged<SkiCarrierSystem>();
            m_Gear = World.GetOrCreateSystemManaged<SkiRiderGearSystem>();
            m_Bodies = new NativeList<Entity>(512, Allocator.Persistent);
            m_BarBoards = new NativeList<Entity>(16, Allocator.Persistent);
            m_Vehicles = new NativeList<Entity>(512, Allocator.Persistent);
            m_Looks = new NativeList<SkierLook>(512, Allocator.Persistent);
            m_Diag = new NativeArray<float>(3, Allocator.Persistent);
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Humans = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<HumanData>(), ComponentType.ReadOnly<CharacterElement>());
            m_StyleMap = new NativeParallelHashMap<Entity, SkiStance.StyleClips>(8, Allocator.Persistent);
            m_PoseDiag = new NativeArray<int>(4, Allocator.Persistent);
            m_WalkBodies = new NativeList<Entity>(64, Allocator.Persistent);
            m_Walked = new NativeList<float>(64, Allocator.Persistent);
            m_WalkClips = new NativeParallelHashMap<Entity, WalkClip>(8, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiRiderComposeSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Last.Complete();
            m_Bodies.Dispose();
            m_Vehicles.Dispose();
            m_BarBoards.Dispose();
            m_Looks.Dispose();
            m_Diag.Dispose();
            m_StyleMap.Dispose();
            m_PoseDiag.Dispose();
            m_WalkBodies.Dispose();
            m_Walked.Dispose();
            m_WalkClips.Dispose();
            base.OnDestroy();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRiderComposeSystem), perfT0);
        }

        private void OnUpdateBody()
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
            m_Looks.Clear();
            int sideways = m_RiderSystem.CopySeated(m_Bodies, m_Vehicles), skierStart = m_Bodies.Length, barStart = skierStart - sideways;
            m_BarBoards.Clear();
            for (int i = barStart; i < skierStart; i++)
                m_BarBoards.Add(m_Gear.GearOf(m_Bodies[i]));
            m_CarrierSystem.CopySeated(m_Bodies, m_Vehicles, m_Looks);
#if SKI_DEV
            TBarLookSystem.Current?.CopySeated(m_Bodies, m_Vehicles);   // the T-bar look test's riders (dev builds only)
#endif
            if (m_Bodies.Length == 0)
                return;
            var job = new ComposeJob
            {
                Bodies = m_Bodies.AsArray(),
                Vehicles = m_Vehicles.AsArray(),
                BarBoards = m_BarBoards.AsArray(),
                BarStart = barStart,
                Relatives = GetComponentLookup<Relative>(true),
                Culling = GetComponentLookup<CullingInfo>(true),
                Interpolated = GetComponentLookup<InterpolatedTransform>(false),
                Diag = m_Diag,
            };
            m_Last = job.Schedule(Dependency);
            if (SkiStance.Pinning && barStart < m_Bodies.Length)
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
                    Looks = m_Looks.AsArray(),
                    Start = barStart,
                    LookStart = skierStart,
                    Working = SkiStance.Working,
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
            m_WalkBodies.Clear();
            m_Walked.Clear();
            m_CarrierSystem.CopyWalkers(m_WalkBodies, m_Walked);
            if (m_WalkBodies.Length > 0)
            {
                if (m_WalkVersion != SkiStance.Version || m_WalkClips.IsEmpty)
                {
                    m_WalkVersion = SkiStance.Version;
                    BuildWalkClips(SkiStance.HumanStyles(EntityManager, m_Humans));
                }
                var walk = new WalkJob
                {
                    Bodies = m_WalkBodies.AsArray(),
                    WalkedM = m_Walked.AsArray(),
                    Standing = (byte)ActivityType.Standing,
                    Clips = m_WalkClips,
                    Culling = GetComponentLookup<CullingInfo>(true),
                    Rides = GetComponentLookup<RidePassengerAnimation>(true),
                    Prefabs = GetComponentLookup<PrefabRef>(true),
                    Characters = GetBufferLookup<CharacterElement>(true),
                    MeshGroups = GetBufferLookup<MeshGroup>(true),
                    Animateds = GetBufferLookup<Animated>(false),
                    Diag = m_PoseDiag,
                };
                m_Last = walk.Schedule(m_Last);
            }
            if (barStart > 0 && !m_WalkClips.IsEmpty)   // no walk clips yet: nobody walked this session
            {
                var stand = new StandJob
                {
                    Bodies = m_Bodies.AsArray(),
                    Count = barStart,
                    Standing = (byte)ActivityType.Standing,
                    Clips = m_WalkClips,
                    Culling = GetComponentLookup<CullingInfo>(true),
                    Rides = GetComponentLookup<RidePassengerAnimation>(true),
                    Prefabs = GetComponentLookup<PrefabRef>(true),
                    Characters = GetBufferLookup<CharacterElement>(true),
                    MeshGroups = GetBufferLookup<MeshGroup>(true),
                    Animateds = GetBufferLookup<Animated>(false),
                };
                m_Last = stand.Schedule(m_Last);
            }
            Dependency = m_Last;
        }

        /// <summary>Per style, the walk clip vanilla gives a walker without a prop (Body, Move, Walking, AnimatedPropID.None, variation 0
        /// of a varied group, the fewest conditions) and its stride speed: the root motion over the clip as
        /// ObjectInterpolateSystem.GetMovementSpeed reads it (motions[range.x], end - start, x frameRate / (frames - 1); without the
        /// body-shape offsets), else the clip's m_MovementSpeed, else 1.4 m/s.</summary>
        private void BuildWalkClips(List<Entity> styles)
        {
            EntityManager em = EntityManager;
            m_WalkClips.Clear();
            int found = 0;
            float minStride = float.MaxValue, maxStride = 0f;
            foreach (Entity s in styles)
            {
                DynamicBuffer<AnimationClip> clips = em.GetBuffer<AnimationClip>(s, true);
                int best = -1, bestBits = int.MaxValue;
                for (int i = 0; i < clips.Length; i++)
                {
                    AnimationClip c = clips[i];
                    if (c.m_Layer != AnimationLayer.Body || c.m_Type != AnimationType.Move || c.m_Activity != ActivityType.Walking ||
                        c.m_PropID != AnimatedPropID.None || (c.m_VariationCount > 1 && c.m_VariationIndex != 0))
                        continue;
                    int bits = math.countbits((uint)c.m_Conditions);
                    if (bits < bestBits)
                    {
                        bestBits = bits;
                        best = i;
                    }
                }
                float stride = 0f;
                if (best >= 0)
                {
                    AnimationClip c = clips[best];
                    if (c.m_MotionRange.y > c.m_MotionRange.x + 1 && em.HasBuffer<AnimationMotion>(s))
                    {
                        DynamicBuffer<AnimationMotion> motions = em.GetBuffer<AnimationMotion>(s, true);
                        if (c.m_MotionRange.x >= 0 && c.m_MotionRange.x < motions.Length)
                        {
                            AnimationMotion m = motions[c.m_MotionRange.x];
                            float frames = c.m_AnimationLength * c.m_FrameRate;
                            stride = math.length(m.m_EndOffset - m.m_StartOffset) * c.m_FrameRate / math.max(1f, frames - 1f);
                        }
                    }
                    if (!(stride > 0.3f))
                        stride = c.m_MovementSpeed;
                    if (!(stride > 0.3f))
                        stride = 1.4f;
                    found++;
                    minStride = math.min(minStride, stride);
                    maxStride = math.max(maxStride, stride);
                }
                m_WalkClips.TryAdd(s, new WalkClip { Clip = (short)best, Stride = stride > 0f ? stride : 1.4f });
            }
            m_WalkClipLine = FormattableString.Invariant($"{found}/{styles.Count} styles with a walk clip, stride {(found > 0 ? minStride : 0f):F2}-{maxStride:F2} m/s");
            Mod.Log.Info($"Skiers [walk]: boot walk clips: {m_WalkClipLine}");
        }

        /// <summary>Dev (bridge op skier "walk"): the walk clip pass of the last frame.</summary>
        public string DevWalkDiag()
        {
            m_Last.Complete();
            return "{\"set\":" + m_PoseDiag[2] + ",\"drawn\":" + m_PoseDiag[3] + ",\"clips\":\"" + m_WalkClipLine + "\"}";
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
