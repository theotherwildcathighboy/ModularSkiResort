// The sound of the lifts: a motor hum at the drive station, wheels that roll in the stations, a short clack when a carrier passes a tower,
// and for the aerial tram its own hum and the wheels of its two cabins. A lift that stands (closed, night, storm, no power) is silent.
//   Where     LiftSoundRules.Table is the one table: volume, pitch, reach and voices of each kind. The nearest sources get the voices,
//             so 20 lifts in view sound like the few that are near. Nothing is heard from farther than about 100 m.
//   Loops     a fixed pool of voice entities, each { PrefabRef -> our effect prefab, EffectInstance }: the way WeatherAudioSystem and
//             AudioGroupingSystem play their sounds (Game.Audio, 1.7.0f1). A Burst job writes the place and tells AudioManager's queue
//             Play or Stop. AudioManager owns the Unity sources and the fades.
//   Passes    the same job asks each tower near the camera whether a carrier's place crossed it in this frame, and queues a one shot.
//   Volume    the World group of the game's mixer: the game's own sliders and its fade on pause hold for us.
// Never saved: the serializer skips every entity with an EffectInstance (Game.Serialization/SerializerSystem.cs:203-211) and a load
// destroys them (ClearSystem). Without the mod nothing of ours is in the save.
// Structural changes: the voices, once per load. Per frame none.
// Never: Editor.
// Mod.cs: UpdateAfter<LiftSoundSystem, ChairPinSystem>(Modification4B), once: a second anchor would run the system twice a frame.
// Engine notes: EngineNotes/LiftSoundSystem.md

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Audio;
using Game.Effects;
using Game.Prefabs;
using Game.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftSoundSystem : GameSystemBase
    {
        internal const int SlotDrive = 1, SlotRollBase = 2, SlotRollTop = 3, SlotTram = 4, SlotCabin = 5;
        private const int RefillEvery = 600;   // frames
        private const int MaxPassesPerFrame = 3;

        /// <summary>A source's name across the builds of the loop cache: its entity and which of its sounds.</summary>
        internal static long KeyOf(Entity e, int slot) => e.Index * 8L + slot;

        private PrefabSystem m_Prefabs;
        private AudioManager m_Audio;
        private CameraUpdateSystem m_Camera;
        private ChairPinSystem m_ChairPin;
        private TramShuttleSystem m_Trams;
        private EntityQuery m_EffectPrefabQuery;
        private ComponentLookup<EffectInstance> m_Instances;
        private readonly LiftSoundAsset m_Asset = new LiftSoundAsset();
        private bool m_Armed, m_Disabled, m_ArmLogged;
        private int m_SeenBuilds = -1, m_Statics, m_RefillAt, m_Refills;
        private double m_LastClockS = -1.0;
        private double m_FadeClockS;   // runs like the game's fades: Time.deltaTime, which Unity caps in a long frame
        private LiftSoundRules.Arming m_Arming = new LiftSoundRules.Arming();
        private readonly LiftSoundRules.ClipState[] m_States = new LiftSoundRules.ClipState[LiftSoundRules.Table.Length];
        private Unity.Mathematics.Random m_Random = new Unity.Mathematics.Random(0x5EED1u);

        private NativeArray<LiftSoundRules.Row> m_Rows;
        private NativeArray<LiftSoundRules.Voice> m_Voices;
        private NativeArray<Entity> m_VoiceEntities, m_KindPrefabs;
        private NativeList<LiftSoundRules.Source> m_Sources;   // the stations' sources, then this frame's trams
        private NativeList<LiftSoundRules.LoopStep> m_Loops;
        private NativeList<LiftSoundRules.Tower> m_Towers;
        private NativeList<double> m_Offsets;
        private NativeArray<float> m_Budget;
        private NativeArray<int> m_Count;    // [0] voices that play or fade, [1] passes of this load
        private JobHandle m_Handle;
        private readonly List<double> m_OffsetScratch = new List<double>();
        private readonly List<(double S, float3 At)> m_TowerScratch = new List<(double, float3)>();

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Audio = World.GetOrCreateSystemManaged<AudioManager>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_ChairPin = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_Trams = World.GetOrCreateSystemManaged<TramShuttleSystem>();
            m_EffectPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<EffectData>(), ComponentType.ReadOnly<PrefabData>());
            m_Instances = GetComponentLookup<EffectInstance>();
            int kinds = LiftSoundRules.Table.Length, voices = LiftSoundRules.VoiceCount;
            m_Rows = new NativeArray<LiftSoundRules.Row>(kinds, Allocator.Persistent);
            m_KindPrefabs = new NativeArray<Entity>(kinds, Allocator.Persistent);
            m_Voices = new NativeArray<LiftSoundRules.Voice>(voices, Allocator.Persistent);
            m_VoiceEntities = new NativeArray<Entity>(voices, Allocator.Persistent);
            m_Sources = new NativeList<LiftSoundRules.Source>(32, Allocator.Persistent);
            m_Loops = new NativeList<LiftSoundRules.LoopStep>(16, Allocator.Persistent);
            m_Towers = new NativeList<LiftSoundRules.Tower>(128, Allocator.Persistent);
            m_Offsets = new NativeList<double>(512, Allocator.Persistent);
            m_Budget = new NativeArray<float>(1, Allocator.Persistent);
            m_Count = new NativeArray<int>(2, Allocator.Persistent);
            Mod.Log.Info($"{nameof(LiftSoundSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Handle.Complete();
            m_Rows.Dispose();
            m_KindPrefabs.Dispose();
            m_Voices.Dispose();
            m_VoiceEntities.Dispose();
            m_Sources.Dispose();
            m_Loops.Dispose();
            m_Towers.Dispose();
            m_Offsets.Dispose();
            m_Budget.Dispose();
            m_Count.Dispose();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Handle.Complete();
            m_Armed = false;   // the voices go with the old city (ClearSystem)
            try
            {
                m_Asset.Register(m_Prefabs, m_EffectPrefabQuery);
            }
            catch (Exception e)
            {
                Mod.Log.Error($"!!! Lifts [sound]: the sounds could not be made, the lifts stay silent this session:\n{e}");
            }
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Handle.Complete();
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_ArmLogged = false;
            m_Statics = m_RefillAt = m_Refills = 0;
            m_SeenBuilds = -1;
            m_LastClockS = -1.0;
            m_FadeClockS = 0.0;
            m_Arming = new LiftSoundRules.Arming();
            m_Sources.Clear();
            m_Loops.Clear();
            m_Towers.Clear();
            m_Offsets.Clear();
            m_Budget[0] = 0f;
            m_Count[0] = m_Count[1] = 0;
            for (int v = 0; v < m_Voices.Length; v++)
            {
                m_Voices[v] = default;
                m_VoiceEntities[v] = Entity.Null;
            }
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftSoundSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                m_Handle.Complete();   // the job of the last frame. AudioManager waited for it at the end of that frame
                if (!m_ArmLogged)
                    Arm();
                Step();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! Lifts [sound]: {e.GetType().Name}: {e.Message}. The lifts are silent until the next load.\n{e}");
                Silence();
            }
        }

        /// <summary>The first frames of a city: makes the voices, looks which kinds the game has initialized, cuts the pass sound. Once
        /// nothing waits any more, one log line says what plays.</summary>
        private void Arm()
        {
            if (m_VoiceEntities[0] == Entity.Null)
                MakeVoices();
            bool last = m_Arming.Next();
            if (m_Asset.Pending)
                m_Arming.Cut(m_Asset.TryCut(last));
            for (int k = 0; k < m_Rows.Length; k++)
            {
                m_States[k] = m_Asset.StateOf(EntityManager, k);
                SetReady(k, m_States[k] == LiftSoundRules.ClipState.Ready);
            }
            if (!m_Arming.Done(m_States, m_Asset.Pending))
                return;
            m_ArmLogged = true;
            SkiLog.Armed("Lifts [sound]", "Lifts [sound] ARMED: " + m_Arming.Line(m_States, m_Asset.Report));
        }

        private void SetReady(int kind, bool ready)
        {
            LiftSoundRules.Row row = m_Rows[kind];
            row.Ready = (byte)(ready ? 1 : 0);
            m_Rows[kind] = row;
        }

        /// <summary>A clip that another mod destroyed: AudioManager would throw at each start of it, in every frame, and take the game's own
        /// sounds with it. The kind is silent until the next load finds a clip again.</summary>
        private void DropLostClips()
        {
            for (int k = 0; k < m_Rows.Length; k++)
                if (m_Rows[k].Ready != 0 && !m_Asset.HasClip(k))
                {
                    SetReady(k, false);
                    Mod.Log.Warn($"Lifts [sound]: the clip of {LiftSoundRules.Table[k].Id} is gone (destroyed by someone else), silent until the next load");
                }
        }

        private void MakeVoices()
        {
            int v = 0;
            for (int k = 0; k < m_Rows.Length; k++)
            {
                LiftSoundDef def = LiftSoundRules.Table[k];
                Entity prefab = m_Asset.EntityOf(def.Kind);
                m_KindPrefabs[k] = prefab;
                m_Rows[k] = new LiftSoundRules.Row { MaxM = def.MaxM, FadeOutS = def.FadeOutS, First = v, Count = def.Voices };
                for (int i = 0; i < def.Voices; i++, v++)
                {
                    Entity e = EntityManager.CreateEntity(ComponentType.ReadWrite<PrefabRef>(), ComponentType.ReadWrite<EffectInstance>());   // perf-sync-ok: the 13 voices, once per load
                    EntityManager.SetComponentData(e, new PrefabRef { m_Prefab = prefab });
                    m_VoiceEntities[v] = e;
                }
            }
        }

        private void Step()
        {
            m_FadeClockS += UnityEngine.Time.deltaTime;
            double clock = m_ChairPin.WheelClockS, dt = m_LastClockS >= 0.0 ? clock - m_LastClockS : 0.0;
            m_LastClockS = clock;
            if (m_ChairPin.WheelBuilds != m_SeenBuilds)
            {
                m_SeenBuilds = m_ChairPin.WheelBuilds;
                ReadLoops();
                dt = 0.0;   // the places are those of this frame already
            }
            if (!(dt >= 0.0 && dt <= LiftSoundRules.MaxStepS))
            {
                m_SeenBuilds = -1;   // the clock jumped: read the carriers' places again on the next frame
                dt = 0.0;
            }
            bool haveCamera = m_Camera.TryGetViewer(out _);
            float3 camera = haveCamera ? m_Camera.position : float3.zero;
            bool near = false;
            for (int l = 0; l < m_Loops.Length; l++)
            {
                LiftSoundRules.LoopStep loop = m_Loops[l];
                double speed = m_ChairPin.WheelSpeedMps(l);
                loop.Phase = LiftSoundRules.Wrap(loop.Phase + loop.Step, loop.Length);
                loop.Step = math.max(0.0, speed * dt);
                loop.On = (byte)(speed > 0.0 ? 1 : 0);
                bool nearLoop = haveCamera && m_ChairPin.NumberLoopNear(l, camera, LiftSoundRules.MaxReachM);
                loop.Near = (byte)(nearLoop ? 1 : 0);
                near |= nearLoop;
                m_Loops[l] = loop;
            }
            m_Sources.Length = m_Statics;
            if (haveCamera)
                near |= m_Trams.AppendSoundSources(camera, m_Sources);
            if (--m_RefillAt <= 0)
            {
                m_RefillAt = RefillEvery;
                if (m_Refills < 20 && m_Asset.Refill() > 0 && m_Refills++ == 0)
                    Mod.Log.Info("Lifts [sound]: the game had freed our sound data; written again (logged once per load)");
            }
            if (!near && m_Count[0] == 0)
                return;   // no lift in reach and no voice that plays or fades

            m_Asset.Shuffle(ref m_Random);
            DropLostClips();   // after the last change of a clip
            m_Instances.Update(this);
            var job = new SoundJob
            {
                Rows = m_Rows, Voices = m_Voices, VoiceEntities = m_VoiceEntities, KindPrefabs = m_KindPrefabs, Sources = m_Sources.AsArray(),
                Loops = m_Loops.AsArray(), Towers = m_Towers.AsArray(), Offsets = m_Offsets.AsArray(), Budget = m_Budget, Count = m_Count,
                Instances = m_Instances, Audio = m_Audio.GetSourceUpdateData(out JobHandle audio), Camera = camera, HaveCamera = haveCamera,
                Now = UnityEngine.Time.realtimeSinceStartup, Dt = UnityEngine.Time.unscaledDeltaTime, FadeNow = (float)m_FadeClockS,
            };
            m_Handle = job.Schedule(JobHandle.CombineDependencies(Dependency, audio));
            Dependency = m_Handle;
            m_Audio.AddSourceUpdateWriter(m_Handle);
        }

        /// <summary>Reads the lifts of a new loop cache (main thread, at a build only).</summary>
        private void ReadLoops()
        {
            m_Loops.Clear();
            m_Towers.Clear();
            m_Offsets.Clear();
            m_Sources.Clear();
            for (int l = 0; l < m_ChairPin.SoundLoops; l++)
            {
                ChairPinSystem.SoundLoop row = m_ChairPin.ReadSoundLoop(l, m_OffsetScratch, m_TowerScratch);
                LiftSoundRules.KindsOf(row.LiftTypeId, out LiftSoundKind drive, out LiftSoundKind roll, out LiftSoundKind pass);
                m_OffsetScratch.Sort();
                m_Loops.Add(new LiftSoundRules.LoopStep
                {
                    Length = row.Length, Phase = row.PhaseM, First = m_Offsets.Length, Count = m_OffsetScratch.Count, Pass = pass,
                });
                foreach (double o in m_OffsetScratch)
                    m_Offsets.Add(o);
                foreach ((double S, float3 At) t in m_TowerScratch)
                    m_Towers.Add(new LiftSoundRules.Tower { S = t.S, Position = t.At, Loop = l, LastS = float.MinValue });
                if (row.HasBase)
                {
                    AddSource(row.Base, SlotDrive, drive, l, row.BaseAt);
                    AddSource(row.Base, SlotRollBase, roll, l, row.BaseAt);
                }
                if (row.HasTop)
                    AddSource(row.Top, SlotRollTop, roll, l, row.TopAt);
            }
            m_Statics = m_Sources.Length;
        }

        private void AddSource(Entity station, int slot, LiftSoundKind kind, int loop, float3 at)
        {
            if (kind != LiftSoundKind.None)
                m_Sources.Add(new LiftSoundRules.Source { Position = at, Key = KeyOf(station, slot), Loop = loop, Kind = kind });
        }

        /// <summary>After a throw: every voice stops (its own fade), so nothing hums on without us.</summary>
        private void Silence()
        {
            try
            {
                m_Handle.Complete();
                SourceUpdateData audio = m_Audio.GetSourceUpdateData(out JobHandle deps);
                deps.Complete();
                for (int v = 0; v < m_VoiceEntities.Length; v++)
                    if (m_VoiceEntities[v] != Entity.Null)
                        audio.Remove(m_VoiceEntities[v]);
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Lifts [sound]: the voices could not be stopped: {e.Message}");
            }
        }

        [BurstCompile]
        private struct SoundJob : IJob
        {
            [ReadOnly] public NativeArray<LiftSoundRules.Row> Rows;
            public NativeArray<LiftSoundRules.Voice> Voices;
            [ReadOnly] public NativeArray<Entity> VoiceEntities, KindPrefabs;
            [ReadOnly] public NativeArray<LiftSoundRules.Source> Sources;
            [ReadOnly] public NativeArray<LiftSoundRules.LoopStep> Loops;
            public NativeArray<LiftSoundRules.Tower> Towers;
            [ReadOnly] public NativeArray<double> Offsets;
            public NativeArray<float> Budget;
            public NativeArray<int> Count;
            public ComponentLookup<EffectInstance> Instances;
            public SourceUpdateData Audio;
            public float3 Camera;
            public bool HaveCamera;
            public float Now, Dt, FadeNow;

            public unsafe void Execute()
            {
                var rows = (LiftSoundRules.Row*)Rows.GetUnsafeReadOnlyPtr();
                var loops = (LiftSoundRules.LoopStep*)Loops.GetUnsafeReadOnlyPtr();
                Count[0] = LiftSoundRules.Assign((LiftSoundRules.Voice*)Voices.GetUnsafePtr(), Voices.Length,
                                                 (LiftSoundRules.Source*)Sources.GetUnsafeReadOnlyPtr(), HaveCamera ? Sources.Length : 0, loops,
                                                 rows, Rows.Length, Camera, FadeNow);
                for (int v = 0; v < Voices.Length; v++)
                {
                    LiftSoundRules.Voice voice = Voices[v];
                    Entity e = VoiceEntities[v];
                    if (voice.Act == LiftSoundRules.VoiceAct.None || !Instances.HasComponent(e))
                        continue;
                    if (voice.Act == LiftSoundRules.VoiceAct.Stop)
                    {
                        Audio.Remove(e);
                        continue;
                    }
                    Instances[e] = new EffectInstance { m_Position = voice.Position, m_Rotation = quaternion.identity, m_Intensity = 1f };
                    Audio.Add(e, new Transform(voice.Position, quaternion.identity));
                }
                if (!HaveCamera)
                    return;
                int* passed = stackalloc int[MaxPassesPerFrame];
                float budget = Budget[0];
                int n = LiftSoundRules.CollectPasses((LiftSoundRules.Tower*)Towers.GetUnsafePtr(), Towers.Length, loops,
                                                     (double*)Offsets.GetUnsafeReadOnlyPtr(), rows, Camera, Now, Dt, ref budget, passed, MaxPassesPerFrame);
                Budget[0] = budget;
                Count[1] += n;
                for (int i = 0; i < n; i++)
                {
                    LiftSoundRules.Tower tower = Towers[passed[i]];
                    Audio.AddTemp(KindPrefabs[(int)Loops[tower.Loop].Pass], new Transform(tower.Position, quaternion.identity));
                }
            }
        }
    }
}
