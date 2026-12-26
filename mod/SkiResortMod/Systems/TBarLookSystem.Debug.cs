#if SKI_DEV
// Dev builds only (SKI_DEV, SkiResortMod.csproj): the published Release DLL does not contain this file.
// TBarLookSystem: the T-bar look test. Up to four riders are pulled up a real
// slope by a hanger and stick with the rules of TBarRules.cs, past at least one tower, so the pose can be judged before anything
// permanent is made. Throwaway: it goes when the real mover carries T-bars.
//
// - Started and stopped by the test bridge (op `tbar`, tools/testbridge/Ski/TestBridgeSystem.TBar.cs) through Prepare, Start, Stop and
//   Read. Prepare checks the arguments before the bridge makes any rider, Start queues; the next Modification4B builds or clears, so the created and deleted entities pass the same
//   frame steps as those of SkiCarrierSystem. It also runs while the game is paused.
// - NOTHING IS SAVED. Towers, bars, rope and track are GameObjects. The skis carry LivePath. The carriers and the riders are taken down in
//   PreSerialize, before any save (also an autosave) reads the world: the test ends there, with one log line. Should a carrier ever reach a
//   save, it is a released grip prefab marked as a ski carrier without a run, which SkiCarrierSystem releases at the load.
// - A pair of riders waits at the load point, is taken by the next bar when the bar's place reaches it, steps off in the unload window,
//   slides aside and waits again. One carrier per pair carries the stick's pose; a rider's Relative never changes.
// - Poses: `standing` = the game's own standing pose (a plain grip prefab as the carrier: SkiSkierCarrierA would give the e-scooter stance),
//   `knees` = the light knee bend of our skiers (SkiStance), pinned by SkiRiderComposeSystem, which gets the riders from CopySeated.
// - The clock is the chairs' (RenderingSystem frame time): it stops with the game and follows its speed.
// Simple on purpose: main thread, no jobs, the ends without wheels (a bar changes lanes at the ends), no station models.
// LOG DISCIPLINE: "T-bar look" lines: started, stopped, the save stop, one EXCEPTION line that ends the test.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Serialization;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TBarLookSystem : GameSystemBase, IPreSerialize
    {
        private const string Tag = "T-bar look";
        /// <summary>The load point's arc (no base wheel is drawn, so the loading ease starts 1 m up the rope) and the bars' spacing, m.</summary>
        private const float LoadS = 5f, BarSpacingM = 15f, EndSpanM = 15f;
        private const int MaxBars = 80, MaxPairs = 2;
        /// <summary>The stop waits this many frames for a rider that cannot be released before it says so.</summary>
        private const int StopPatienceFrames = 120;

        internal static TBarLookSystem Current { get; private set; }

        private enum State { Idle, Starting, Running, Stopping }

        /// <summary>The numbers of one test, as the bridge sends them.</summary>
        private struct Setup
        {
            public string MeshFile;
            public float2 A, B;
            public float[] Speeds;
            public float Rake, Ahead, Lean;
            public int Tower;            // TBarRules.Tower*, TowerNone = pick by the band
            public bool[] Knees;         // per rider
            public Entity[] Riders;
        }

        private struct Bar
        {
            public GameObject Hanger, Stick;
            public float Q;              // the arc on the loop: the up lane first, then the down lane
            public double ReleasedAt;    // the lift clock when its riders stepped off, negative = they did not
            public Pair Riders;          // null = empty
        }

        private enum Phase { Wait, Ride, Off }

        private sealed class Pair
        {
            public Entity Carrier;
            public Entity[] Riders = new Entity[TBarRules.Seats], Skis = new Entity[TBarRules.Seats];
            public Phase Phase;
            public float D, Out;         // where the pair stands on the plan while it is on no bar: along the line, out from the axis
            public double Since;
        }

        private SkiRiderSystem m_Riders;
        private TerrainSystem m_Terrain;
        private RenderingSystem m_Rendering;
        private PrefabSystem m_Prefabs;
        private SkiPrefabCatalogSystem m_Catalog;
        private EntityQuery m_ObjectPrefabs;

        private State m_State;
        private Setup m_Setup;
        private bool m_InGame;
        private string m_Error, m_StopWhy;
        private int m_StopFrames;

        private TerrainHeightData m_Heights;
        private float2 m_Dir;
        private float3 m_Origin;
        private float m_LengthM, m_TopS;
        private float[] m_SupportD, m_SupportY, m_ArcAt;     // the rope's supports; the arc at every ArcStepM of plan length
        private const float ArcStepM = 0.5f;
        private Bar[] m_Bars = Array.Empty<Bar>();
        private readonly List<Pair> m_Pairs = new List<Pair>(), m_Queue = new List<Pair>();   // all; the waiting ones, the front first
        private double m_LastTimeS, m_ClockS;
        private int m_SpeedIndex, m_Laps, m_Boarded, m_SteppedOff;
        private float m_MinReach, m_MaxReach, m_WorstFeet;
        private string m_TowerList = "", m_Refusal = "";

        private float3 Right => new float3(m_Dir.y, 0f, -m_Dir.x);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_ObjectPrefabs = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            Current = this;
        }

        protected override void OnDestroy()
        {
            DestroyDrawn();
            if (Current == this)
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_InGame = false;
            Forget();   // the riders and carriers go with the old world
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Forget();
            m_InGame = mode == GameMode.Game;
        }

        // ================================================================ the bridge's three calls

        /// <summary>Checks a test and keeps it for Start. <paramref name="line"/> = x1, z1, x2, z2 (the lower end first or last). <paramref name="tower"/> = 41, 44, 48
        /// or 0 (picked by the band). Angles in degrees. Throws with one sentence when it cannot start.</summary>
        public void Prepare(string meshFile, float[] line, float[] speeds, float rakeDeg, float aheadM, float leanDeg, int tower)
        {
            if (!m_InGame)
                throw new InvalidOperationException("no city is loaded");
            if (m_State != State.Idle)
                throw new InvalidOperationException($"a look test is {m_State.ToString().ToLowerInvariant()}: stop it first");
            if (!File.Exists(meshFile))
                throw new FileNotFoundException($"no mesh file {meshFile}: node tools/testbridge/tbar-look-meshes.mjs <asset import folder> <out file>");
            if (line == null || line.Length != 4)
                throw new ArgumentException("line: x1, z1, x2, z2");
            var a = new float2(line[0], line[1]);
            var b = new float2(line[2], line[3]);
            float length = math.distance(a, b);
            if (!(length >= 50f && length <= 400f))
                throw new ArgumentException($"line: {length:F0} m, the look test takes 50 to 400 m");
            if (speeds == null || speeds.Length == 0 || Array.Exists(speeds, v => !(v >= 0.2f && v <= 6f)))
                throw new ArgumentException("speeds: 0.2 to 6 m/s");
            if (!(rakeDeg >= 0f && rakeDeg <= 30f) || !(math.abs(aheadM) <= 1f) || !(math.abs(leanDeg) <= 30f))
                throw new ArgumentException("rake 0 to 30, lean -30 to 30 degrees, ahead -1 to 1 m");
            int kind = tower == 0 ? TBarRules.TowerNone : tower == 41 ? TBarRules.Tower41 : tower == 44 ? TBarRules.Tower44 : tower == 48 ? TBarRules.Tower48
                : throw new ArgumentException("tower: 41, 44, 48 or 0");
            m_Heights = m_Terrain.GetHeightData();
            if (!m_Heights.isCreated)
                throw new InvalidOperationException("no terrain heights yet");
            if (Ground(a) > Ground(b))
                (a, b) = (b, a);
            m_Setup = new Setup
            {
                MeshFile = meshFile, A = a, B = b, Speeds = speeds, Rake = math.radians(rakeDeg), Ahead = aheadM, Lean = math.radians(leanDeg),
                Tower = kind,
            };
            m_SpeedIndex = 0;
            LayLine();
            m_Error = null;
        }

        /// <summary>Queues the prepared test with these riders (walking residents, seat by seat), each with its pose.</summary>
        public string Start(Entity[] riders, bool[] knees)
        {
            if (!m_InGame || m_State != State.Idle || m_Setup.MeshFile == null)
                throw new InvalidOperationException("prepare the look test first");
            if (riders == null || riders.Length == 0 || riders.Length > MaxPairs * TBarRules.Seats || knees == null || knees.Length != riders.Length)
                throw new ArgumentException($"riders: 1 to {MaxPairs * TBarRules.Seats}, each with its pose");
            m_Setup.Riders = riders;
            m_Setup.Knees = knees;
            m_State = State.Starting;
            return Read();
        }

        /// <summary>Queues the end of the test: the riders walk on, everything it made goes.</summary>
        public string Stop()
        {
            BeginStop("the bridge");
            return Read();
        }

        /// <summary>The state as JSON.</summary>
        public string Read()
        {
            var sb = new StringBuilder("{");
            void Add(string key, string json) => sb.Append(sb.Length > 1 ? "," : "").Append('"').Append(key).Append("\":").Append(json);
            string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            string P(float d) { float2 p = Plan(d, 0f); return $"[{N(p.x)},{N(Ground(p))},{N(p.y)}]"; }
            Add("state", $"\"{m_State.ToString().ToLowerInvariant()}\"");
            if (m_Error != null)
                Add("error", "\"" + m_Error.Replace("\\", "/").Replace("\"", "'").Replace("\r", " ").Replace("\n", " ") + "\"");
            int seated = 0;
            foreach (Pair p in m_Pairs)
                foreach (Entity r in p.Riders)
                    seated += SeatedOn(r, p.Carrier) ? 1 : 0;
            Add("riders", seated.ToString(CultureInfo.InvariantCulture));
            Add("carriers", m_Pairs.Count.ToString(CultureInfo.InvariantCulture));
            Add("objects", m_Objects.Count.ToString(CultureInfo.InvariantCulture));
            if (m_State == State.Starting || m_State == State.Running)
            {
                m_Heights = m_Terrain.GetHeightData();
                Add("lengthM", N(m_LengthM));
                Add("gradeMax", N(MaxGrade()));
                Add("lineRefusal", $"\"{m_Refusal}\"");
                Add("towers", $"\"{m_TowerList}\"");
                Add("speedMps", N(m_Setup.Speeds[m_SpeedIndex]));
                Add("laps", math.max(0, m_Laps).ToString(CultureInfo.InvariantCulture));
                Add("boarded", m_Boarded.ToString(CultureInfo.InvariantCulture));
                Add("steppedOff", m_SteppedOff.ToString(CultureInfo.InvariantCulture));
                if (m_MaxReach > 0f)
                    Add("reach", $"{{\"min\":{N(m_MinReach)},\"max\":{N(m_MaxReach)},\"allowed\":[{N(TBarRules.RestReachM)},{N(TBarRules.MaxReachM)}],\"worstFeetM\":{N(m_WorstFeet)}}}");
                Add("loadAt", P(PlanOf(LoadS)));
                Add("towerAt", P(m_SupportD[m_SupportD.Length / 2]));
                Add("unloadAt", P(PlanOf(m_TopS - TBarRules.UnloadFromM)));
            }
            return sb.Append('}').ToString();
        }

        // ================================================================ the frame

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TBarLookSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_State == State.Idle)
                return;
            try
            {
                m_Heights = m_Terrain.GetHeightData();
                if (m_State == State.Starting)
                    Build();
                if (m_State == State.Running)
                    Step();
                if (m_State == State.Stopping)
                    TakeDown();
            }
            catch (Exception e)
            {
                bool again = m_State == State.Stopping;
                m_Error = $"{e.GetType().Name}: {e.Message}";
                Mod.Log.Error($"!!! {nameof(TBarLookSystem)} EXCEPTION: the look test ends:\n{e}");
                DestroyDrawn();
                if (again)
                    Forget();   // the take-down itself threw: SkiCustodyHeal keeps or releases what is left
                else
                    BeginStop("an exception");
            }
        }

        /// <summary>Before any save, also an autosave: the test ends and its riders are back in the city.</summary>
        public void PreSerialize(Context context)
        {
            if (m_State == State.Idle)
                return;
            BeginStop("a save");
            try
            {
                m_Heights = m_Terrain.GetHeightData();
                TakeDown();
            }
            catch (Exception e)
            {
                m_Error = $"{e.GetType().Name}: {e.Message}";
                Mod.Log.Error($"!!! {nameof(TBarLookSystem)} EXCEPTION at a save:\n{e}");
            }
        }

        /// <summary>The seated riders with their carriers, for SkiRiderComposeSystem's drawn pose and its stance pin.</summary>
        internal void CopySeated(NativeList<Entity> bodies, NativeList<Entity> vehicles)
        {
            if (m_State != State.Running)
                return;
            foreach (Pair p in m_Pairs)
                foreach (Entity r in p.Riders)
                    if (SeatedOn(r, p.Carrier))
                    {
                        bodies.Add(r);
                        vehicles.Add(p.Carrier);
                    }
        }

        // ================================================================ the line

        private float2 Plan(float d, float outM) => m_Setup.A + m_Dir * d + new float2(m_Dir.y, -m_Dir.x) * outM;

        private float Ground(float2 xz) => TerrainUtils.SampleHeight(ref m_Heights, new float3(xz.x, 0f, xz.y));

        /// <summary>The snow under the riders: the ground and the drawn track.</summary>
        private struct Snow : ITBarGround
        {
            public TBarLookSystem Look;
            public float HeightAt(float2 xz)
            {
                float2 rel = xz - Look.m_Setup.A;
                float along = math.dot(rel, Look.m_Dir), outM = math.dot(rel, new float2(Look.m_Dir.y, -Look.m_Dir.x));
                bool track = along >= Look.TrackFrom && along <= Look.TrackTo;
                return Look.Ground(xz) + (track ? TBarRules.TrackLift(outM) : 0f);
            }
        }

        private float TrackFrom => 0f;
        private float TrackTo => m_LengthM;

        /// <summary>The supports (both ends at the station rope's height, a tower EndSpanM from each end, the others between), the rope's arc,
        /// and what the rules say about this ground. The end towers stand close: the sag of a long first span takes the low station rope
        /// under the shortest reach (TBarTests TB-17).</summary>
        private void LayLine()
        {
            m_LengthM = math.distance(m_Setup.A, m_Setup.B);
            m_Dir = (m_Setup.B - m_Setup.A) / m_LengthM;
            m_Origin = new float3(m_Setup.A.x, Ground(m_Setup.A), m_Setup.A.y);
            float between = m_LengthM - 2f * EndSpanM;
            int inner = math.max(between >= 40f ? 2 : 1, (int)math.ceil(between / TBarRules.SpanMaxM)), spans = inner + 2;
            m_SupportD = new float[spans + 1];
            m_SupportY = new float[spans + 1];
            m_Towers = new int[spans + 1];
            var names = new List<string>();
            for (int i = 0; i <= spans; i++)
            {
                bool end = i == 0 || i == spans;
                float d = m_SupportD[i] = i == 0 ? 0f : i == spans ? m_LengthM : EndSpanM + between * (i - 1) / inner;
                int tower = m_Setup.Tower;
                if (!end && tower == TBarRules.TowerNone)
                {
                    float grade = (Ground(Plan(d + 5f, 0f)) - Ground(Plan(d - 5f, 0f))) / 10f;
                    tower = TBarRules.PickTower(TBarRules.RopeMin(grade), TBarRules.RopeMax(grade));
                    if (tower == TBarRules.TowerNone)
                        tower = TBarRules.Tower44;
                }
                m_Towers[i] = end ? TBarRules.TowerNone : tower;
                m_SupportY[i] = Ground(Plan(d, 0f)) + (end ? TBarRules.StationRopeM : TBarRules.TowerRopeM(tower));
                if (!end)
                    names.Add(TBarRules.TowerMesh(tower, false));
            }
            m_TowerList = string.Join(", ", names);
            int n = (int)math.ceil(m_LengthM / ArcStepM);
            m_ArcAt = new float[n + 1];
            for (int i = 1; i <= n; i++)
            {
                float d0 = math.min((i - 1) * ArcStepM, m_LengthM), d1 = math.min(i * ArcStepM, m_LengthM);
                m_ArcAt[i] = m_ArcAt[i - 1] + math.length(new float2(d1 - d0, RopeY(d1) - RopeY(d0)));
            }
            m_TopS = m_ArcAt[n];
            Samples(out float[] mid, out float[] left, out float[] right);
            m_Refusal = TBarRules.KeyOf(TBarRules.LineRefusal(math.max(m_LengthM, TBarRules.MinLengthM), mid, left, right, SampleStepM, false, 0f)) ?? "none";
            // The towers here stand at even distances, not where the lift tool's planner puts them, so a bump can come near the rope.
            var snow = new Snow { Look = this };
            float lo = float.MaxValue, hi = float.MinValue;
            for (float d = TBarRules.LoadPointM; d < m_LengthM - TBarRules.UnloadFromM; d += 0.5f)
            {
                float reach = TBarRules.RawReach(ref snow, RopePoint(d, TBarRules.HalfGaugeM), m_Dir, m_Setup.Rake, m_Setup.Ahead);
                lo = math.min(lo, reach);
                hi = math.max(hi, reach);
            }
            if (TBarRules.BandRefusal(lo, hi) != TBarRefusal.None)
                m_Refusal = m_Refusal == "none" ? TBarRules.KeyOf(TBarRefusal.Band) : m_Refusal + ", " + TBarRules.KeyOf(TBarRefusal.Band);
        }

        private int[] m_Towers = Array.Empty<int>();
        private const float SampleStepM = 2f;

        private void Samples(out float[] mid, out float[] left, out float[] right)
        {
            int n = (int)(m_LengthM / SampleStepM) + 1;
            mid = new float[n];
            left = new float[n];
            right = new float[n];
            for (int i = 0; i < n; i++)
            {
                mid[i] = Ground(Plan(i * SampleStepM, TBarRules.HalfGaugeM));
                left[i] = Ground(Plan(i * SampleStepM, TBarRules.TrackInnerM));
                right[i] = Ground(Plan(i * SampleStepM, TBarRules.TrackOuterM));
            }
        }

        private float MaxGrade()
        {
            Samples(out float[] mid, out float[] _, out float[] _);
            return TBarRules.MaxGradeUp(mid, SampleStepM, TBarRules.GradeWindowM);
        }

        private float RopeY(float d)
        {
            int i = 0;
            while (i + 2 < m_SupportD.Length && d > m_SupportD[i + 1])
                i++;
            float span = m_SupportD[i + 1] - m_SupportD[i], t = math.saturate((d - m_SupportD[i]) / span);
            return math.lerp(m_SupportY[i], m_SupportY[i + 1], t) - 4f * TBarRules.SagM(span) * t * (1f - t);
        }

        private float3 RopePoint(float d, float outM)
        {
            float2 xz = Plan(d, outM);
            return new float3(xz.x, RopeY(d), xz.y);
        }

        /// <summary>The plan distance at arc <paramref name="s"/> of the rope.</summary>
        private float PlanOf(float s)
        {
            int i = Array.BinarySearch(m_ArcAt, s);
            if (i < 0)
                i = ~i;
            i = math.clamp(i, 1, m_ArcAt.Length - 1);
            float t = math.saturate((s - m_ArcAt[i - 1]) / math.max(1e-4f, m_ArcAt[i] - m_ArcAt[i - 1]));
            return math.min((i - 1 + t) * ArcStepM, m_LengthM);
        }

        // ================================================================ start and stop

        private void Build()
        {
            LoadModels(m_Setup.MeshFile);
            quaternion yaw = Yaw(m_Dir);
            for (int i = 1; i + 1 < m_SupportD.Length; i++)
            {
                float d = m_SupportD[i];
                float2 xz = Plan(d, 0f);
                const float e = 0.25f;
                SpawnTower(m_Towers[i], new float3(xz.x, Ground(xz), xz.y), yaw, (RopeY(d) - RopeY(d - e)) / e, (RopeY(d + e) - RopeY(d)) / e);
            }
            SpawnRope(TBarRules.HalfGaugeM);
            SpawnRope(-TBarRules.HalfGaugeM);
            SpawnTrack(TrackFrom, TrackTo);
            m_Bars = new Bar[math.clamp((int)(2f * m_TopS / BarSpacingM), 2, MaxBars)];
            for (int i = 0; i < m_Bars.Length; i++)
                m_Bars[i] = new Bar { Hanger = Spawn("SkiTBarHangerA"), Stick = Spawn("SkiTBarStickA"), Q = Wrap(LoadS - 12f + i * BarSpacingM), ReleasedAt = -1.0 };
            Entity grip = Entity.Null;
            foreach (Entity e in m_Catalog.GripTypes.Keys)
            {
                grip = e;   // a released prefab of ours, never drawn (Unspawned); no activity prop, so Standing is the game's own pose
                break;
            }
            if (grip == Entity.Null)
                throw new InvalidOperationException("no grip prefab of ours is loaded: no carrier for the riders");
            GearPrefab skis = PrefabLookup.FindGear(m_Prefabs, m_ObjectPrefabs, EntityManager, SkiCarrierSystem.SkisPrefabName);
            int seated = 0;
            for (int k = 0; k * TBarRules.Seats < m_Setup.Riders.Length; k++)
            {
                var pair = new Pair { Phase = Phase.Wait, D = WaitD(k), Out = TBarRules.HalfGaugeM };
                m_Pairs.Add(pair);
                m_Queue.Add(pair);
                Transform pose = StandingPose(pair);
                pair.Carrier = CreateCarrier(grip, pose);
                for (int seat = 0; seat < TBarRules.Seats; seat++)
                {
                    int i = k * TBarRules.Seats + seat;
                    if (i >= m_Setup.Riders.Length)
                        continue;
                    TBarRules.RiderSeat(seat, out float3 at, out quaternion rot, m_Setup.Rake, m_Setup.Ahead);
                    rot = math.mul(rot, quaternion.RotateX(m_Setup.Lean));
                    ActivityType activity = m_Setup.Knees[i] ? (ActivityType)SkiStance.Activity : ActivityType.Standing;
                    if (!m_Riders.LookSeat(m_Setup.Riders[i], pair.Carrier, at, rot, activity))
                        continue;
                    pair.Riders[seat] = m_Setup.Riders[i];
                    pair.Skis[seat] = CreateSkis(skis, pose, (ushort)(7919 * (i + 1)));
                    seated++;
                }
            }
            if (seated == 0)
                throw new InvalidOperationException("none of the riders could be seated");
            m_ClockS = 0.0;
            m_LastTimeS = TimeS();
            m_SpeedIndex = m_Boarded = m_SteppedOff = 0;
            m_Laps = -1;   // the first bar starts just below the line: its first crossing begins round 0
            m_MinReach = float.MaxValue;
            m_MaxReach = m_WorstFeet = 0f;
            m_State = State.Running;
            Mod.Log.Info(FormattableString.Invariant(
                $"{Tag}: started, {m_LengthM:F0} m, {m_TowerList}, {m_Bars.Length} bars, {seated} rider(s), ground rule: {m_Refusal}"));
        }

        /// <summary>The carrier of one pair: SkiCarrierSystem.CreateCarrier's shape on a plain grip prefab. Its marker points at itself, so
        /// SkiCustodyHeal keeps its riders while the test runs.</summary>
        private Entity CreateCarrier(Entity prefab, Transform pose)
        {
            EntityManager em = EntityManager;
            Entity carrier;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                em.CreateEntity(em.GetComponentData<ObjectData>(prefab).m_Archetype, one);
                carrier = one[0];
            }
            em.RemoveComponent<Static>(carrier);   // SAVED-OK: taken down before every save (PreSerialize)
            if (em.HasComponent<Owner>(carrier))
                em.RemoveComponent<Owner>(carrier);
            em.AddComponent<Stopped>(carrier);
            em.AddComponent<Unspawned>(carrier);
            em.AddComponent<AmusementRideCart>(carrier);
            em.AddComponentData(carrier, new SkiCustodyVehicle(SkiCustodyRules.KindSkiCarrier, carrier));   // SPARE-OK: a new carrier, a new marker
            EntityManager.Set(carrier, new PrefabRef(prefab));
            EntityManager.Set(carrier, pose);
            EntityManager.Set(carrier, new InterpolatedTransform(pose));
            return carrier;
        }

        private Entity CreateSkis(GearPrefab skis, Transform pose, ushort seed) =>
            skis.Prefab == Entity.Null ? Entity.Null : PrefabLookup.SpawnLiveProp(EntityManager, skis.Prefab, skis.Live, skis.Archetype, pose, seed);

        private void BeginStop(string why)
        {
            if (m_State == State.Idle || m_State == State.Stopping)
                return;
            m_StopWhy = why;
            m_StopFrames = 0;
            m_State = State.Stopping;
        }

        /// <summary>Releases the riders, then deletes what the test made. A carrier with a rider still on it stays for the next frame: a
        /// creature whose vehicle is gone is deleted by the game.</summary>
        private void TakeDown()
        {
            DestroyDrawn();
            m_Bars = Array.Empty<Bar>();
            m_Queue.Clear();
            EntityManager em = EntityManager;
            for (int i = m_Pairs.Count - 1; i >= 0; i--)
            {
                Pair p = m_Pairs[i];
                bool empty = true;
                for (int seat = 0; seat < p.Riders.Length; seat++)
                {
                    if (p.Riders[seat] != Entity.Null && m_Riders.LookRelease(p.Riders[seat], p.Carrier))
                        p.Riders[seat] = Entity.Null;
                    empty &= p.Riders[seat] == Entity.Null;
                    if (Live(p.Skis[seat]))
                        em.AddComponent<Deleted>(p.Skis[seat]);
                    p.Skis[seat] = Entity.Null;
                }
                if (!empty)
                    continue;
                if (Live(p.Carrier))
                    em.AddComponent<Deleted>(p.Carrier);
                m_Pairs.RemoveAt(i);
            }
            if (m_Pairs.Count == 0)
            {
                Mod.Log.Info($"{Tag}: stopped by {m_StopWhy}, {m_Boarded} boarding(s), {m_SteppedOff} stepped off, nothing left");
                Forget();
            }
            else if (++m_StopFrames == StopPatienceFrames)
            {
                m_Error = $"{m_Pairs.Count} carrier(s) still hold a rider that could not be released";
                Mod.Log.Error($"{Tag}: {m_Error}; tried every frame");
            }
        }

        /// <summary>Drops the state without touching an entity.</summary>
        private void Forget()
        {
            DestroyDrawn();
            m_Pairs.Clear();
            m_Queue.Clear();
            m_Setup = default;
            m_Bars = Array.Empty<Bar>();
            m_State = State.Idle;
            m_SpeedIndex = 0;
        }

        // ================================================================ the motion

        private double TimeS() => ((double)m_Rendering.frameIndex + m_Rendering.frameTime) / 60.0;

        private float Wrap(float q)
        {
            float loop = 2f * m_TopS;
            q = math.fmod(q, loop);
            return q < 0f ? q + loop : q;
        }

        private static quaternion Yaw(float2 dir) => quaternion.LookRotationSafe(new float3(dir.x, 0f, dir.y), math.up());

        private void Step()
        {
            double now = TimeS();
            float dt = (float)math.clamp(now - m_LastTimeS, 0.0, 0.5);
            m_LastTimeS = now;
            m_ClockS += dt;
            float move = dt * m_Setup.Speeds[m_SpeedIndex];
            var snow = new Snow { Look = this };
            for (int i = 0; i < m_Bars.Length; i++)
            {
                Bar bar = m_Bars[i];
                float q = Wrap(bar.Q + move);
                if (q < bar.Q)
                {
                    bar.ReleasedAt = -1.0;   // a new round
                    if (i == 0 && ++m_Laps > 0)
                        m_SpeedIndex = (m_SpeedIndex + 1) % m_Setup.Speeds.Length;   // the next speed with each round of the first bar
                }
                bar.Q = q;
                TBarRules.Pose pose;
                float emptyYaw = TBarRules.EmptyYaw(i);
                if (q >= m_TopS)
                {
                    float d = PlanOf(2f * m_TopS - q);
                    pose = TBarRules.PoseOf(RopePoint(d, -TBarRules.HalfGaugeM), Yaw(-m_Dir), 0f, TBarRules.RestReachM, emptyYaw, m_Setup.Rake);
                    if (bar.Riders != null)
                        StepOff(ref bar, m_LengthM);   // only after one very long frame: the window ends 4.5 m before
                }
                else
                {
                    float d = PlanOf(q);
                    float3 rope = RopePoint(d, TBarRules.HalfGaugeM);
                    float raw = TBarRules.RawReach(ref snow, rope, m_Dir, m_Setup.Rake, m_Setup.Ahead);
                    float feetD = d - (TBarRules.ClampReach(raw) * math.sin(m_Setup.Rake) - m_Setup.Ahead);
                    if (bar.Riders == null && m_Queue.Count > 0 && q >= LoadS - 1f && q <= LoadS + TBarRules.BoardUntilM)
                        TakePair(ref bar, feetD, move);
                    if (bar.Riders != null && TBarRules.UnloadDue(q, m_TopS))
                        StepOff(ref bar, feetD);
                    float b = TBarRules.Engage(q, LoadS, bar.Riders != null, bar.ReleasedAt < 0.0 ? -1f : (float)(m_ClockS - bar.ReleasedAt));
                    pose = TBarRules.PoseOf(rope, Yaw(m_Dir), b, TBarRules.ReachNow(raw, b), emptyYaw, m_Setup.Rake);
                    if (bar.Riders != null)
                    {
                        m_MinReach = math.min(m_MinReach, raw);
                        m_MaxReach = math.max(m_MaxReach, raw);
                        PlaceCarrier(bar.Riders, new Transform(pose.StickPos, pose.StickRot), ref snow, true);
                    }
                }
                Place(bar.Hanger, pose.HangerPos, pose.HangerRot);
                Place(bar.Stick, pose.StickPos, pose.StickRot);
                m_Bars[i] = bar;
            }
            foreach (Pair pair in m_Pairs)
                if (pair.Phase != Phase.Ride)
                {
                    Walk(pair, dt);
                    PlaceCarrier(pair, StandingPose(pair), ref snow, false);
                }
        }

        /// <summary>The front pair goes with this bar when the bar's place has just reached it (a pair still on its way to the front waits for
        /// the next bar: nobody jumps).</summary>
        private void TakePair(ref Bar bar, float feetD, float move)
        {
            Pair front = m_Queue[0];
            float past = feetD - front.D;
            if (past < 0f || past > math.max(0.3f, move + 0.05f))
                return;
            m_Queue.RemoveAt(0);
            front.Phase = Phase.Ride;
            bar.Riders = front;
            m_Boarded++;
        }

        private void StepOff(ref Bar bar, float feetD)
        {
            Pair pair = bar.Riders;
            pair.Phase = Phase.Off;
            pair.D = feetD;
            pair.Out = TBarRules.HalfGaugeM;
            pair.Since = m_ClockS;
            bar.Riders = null;
            bar.ReleasedAt = m_ClockS;
            m_SteppedOff++;
        }

        /// <summary>The waiting places: the first under the bar's place at the load point, the others 2.2 m behind each other.</summary>
        private float WaitD(int slot) => PlanOf(LoadS) - 0.5f - 2.2f * slot;

        /// <summary>A pair on no bar: after the ride it stands a second and slides to the side; four seconds later it waits at the load point
        /// again, and moves up when the pair before it left.</summary>
        private void Walk(Pair p, float dt)
        {
            if (p.Phase == Phase.Off)
            {
                double t = m_ClockS - p.Since;
                if (t > 1.0)
                    p.Out += 1.5f * dt;
                if (t < 4.0)
                    return;
                p.Phase = Phase.Wait;
                p.Out = TBarRules.HalfGaugeM;
                p.D = WaitD(m_Queue.Count);
                m_Queue.Add(p);
                return;
            }
            p.D += math.clamp(WaitD(m_Queue.IndexOf(p)) - p.D, -1.5f * dt, 1.5f * dt);
        }

        /// <summary>The carrier pose that stands a pair on the snow at its place: the pose the stick would have there, so the riders'
        /// Relative stays the same on and off the bar.</summary>
        private Transform StandingPose(Pair p)
        {
            quaternion yaw = Yaw(m_Dir), rot = math.mul(yaw, quaternion.RotateX(m_Setup.Rake));
            float2 feet = Plan(p.D, p.Out);
            var snow = new Snow { Look = this };
            float3 bar = new float3(feet.x, snow.HeightAt(feet) + TBarRules.CrossbarM, feet.y) - math.mul(yaw, new float3(0f, 0f, m_Setup.Ahead));
            return new Transform(bar - math.mul(rot, TBarRules.BarPivot), rot);
        }

        /// <summary>Writes the carrier's pose (the riders follow in SkiRiderComposeSystem) and lays each rider's skis on the snow.</summary>
        private void PlaceCarrier(Pair p, Transform pose, ref Snow snow, bool riding)
        {
            WritePose(p.Carrier, pose);
            for (int seat = 0; seat < TBarRules.Seats; seat++)
            {
                if (p.Riders[seat] == Entity.Null)
                    continue;
                TBarRules.RiderSeat(seat, out float3 at, out quaternion rot, m_Setup.Rake, m_Setup.Ahead);
                float3 feet = pose.m_Position + math.mul(pose.m_Rotation, at);
                if (riding)
                {
                    float miss = feet.y - snow.HeightAt(feet.xz);
                    if (math.abs(miss) > math.abs(m_WorstFeet))
                        m_WorstFeet = miss;
                }
                float3 fwd = math.mul(math.mul(pose.m_Rotation, rot), new float3(0f, 0f, 1f)), right = new float3(fwd.z, 0f, -fwd.x);
                float3 boot = OnSnow(ref snow, feet + fwd * RiderGearRules.StandBootZ);
                quaternion ground = RiderGearRules.GroundRotation(OnSnow(ref snow, boot - fwd * RiderGearRules.SkiTailM), OnSnow(ref snow, boot + fwd * RiderGearRules.SkiTipM),
                    OnSnow(ref snow, boot - right * 0.3f), OnSnow(ref snow, boot + right * 0.3f));
                RiderGearRules.LineGear(SkiCarrierRules.BoardNone, false, boot, ground, out float3 gp, out quaternion gr);
                WritePose(p.Skis[seat], new Transform(gp, gr));
            }
        }

        private static float3 OnSnow(ref Snow snow, float3 p)
        {
            p.y = snow.HeightAt(p.xz);
            return p;
        }

        private static readonly Bounds3 s_Bounds = new Bounds3(new float3(-1.2f, -1.2f, -1.2f), new float3(1.2f, 2.4f, 1.6f));

        private void WritePose(Entity e, Transform pose)
        {
            if (!Live(e))
                return;
            EntityManager em = EntityManager;
            em.SetComponentData(e, pose);
            if (em.HasComponent<InterpolatedTransform>(e))
                em.SetComponentData(e, new InterpolatedTransform(pose));
            if (em.TryGetComponent(e, out CullingInfo ci))
            {
                ci.m_Bounds = ObjectUtils.CalculateBounds(pose.m_Position, pose.m_Rotation, s_Bounds);
                em.SetComponentData(e, ci);
            }
        }

        private bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e);

        private bool SeatedOn(Entity rider, Entity carrier) =>
            Live(rider) && EntityManager.TryGetComponent(rider, out CurrentVehicle v) && v.m_Vehicle == carrier;
    }
}
#endif
