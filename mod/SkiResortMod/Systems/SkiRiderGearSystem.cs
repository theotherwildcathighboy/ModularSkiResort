// SkiRiderGearSystem: the riders' gear off the runs, on a chair, in a lift line and in a gondola cabin (RiderGearRules: poses, modes).
// One skis-or-board and one poles entity per geared rider, never saved (LivePath); the ski carrier keeps its own set (top hand-off).
// Phase: Modification4B, right AFTER ChairPinSystem (Mod.cs): the pose job reads this frame's chair Transform, so gear never lags its chair.
// LOG DISCIPLINE: "Riders [gear]": ARMED once per load, a ledger every SummaryEveryFrames frames while gear is worn and the sim runs, or counts moved, an
// EXCEPTION line that turns the system off for the load. Every line is written after the frame's timer.
// Engine notes: EngineNotes/SkiRiderGearSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;   // LivePath
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;
using Purpose = Colossal.Serialization.Entities.Purpose;   // Game.Citizens has a Purpose too

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderGearSystem : GameSystemBase
    {
        /// <summary>Frames between the scans of the rider table (new riders to gear, the season, leaving).</summary>
        private const int ScanEvery = 8;
        private const int SummaryEveryFrames = 4096;
        private const int CostSamples = 600;

        /// <summary>One geared rider, as the pose job reads it.</summary>
        private struct GearItem
        {
            public Entity Body, Vehicle, Gear, Poles;
            public byte Mode, Board;
            public float Scale;
            public int Seats;              // a cabin's floor (ModeCabin): its seats and rider datum (SkiCatalog gondola)
            public float SeatTopM, SeatZM;
        }

        private SimulationSystem m_Simulation;
        private TerrainSystem m_Terrain;
        private PrefabSystem m_Prefabs;
        private SkiRiderSystem m_Riders;
        private readonly GearRoster<Entity, GearItem> m_Table = new GearRoster<Entity, GearItem>();   // body -> its gear
        private NativeList<GearItem> m_JobItems;   // the table's copy for the pose job
        private readonly List<GearRider> m_Scan = new List<GearRider>(256);
        private readonly HashSet<Entity> m_Wanted = new HashSet<Entity>();
        private readonly List<string> m_FrameLines = new List<string>();
        private readonly SkiCostRing m_CostRing = new SkiCostRing(CostSamples);
        private GearPrefab m_Skis, m_SkisCarry, m_Board, m_Poles;
        private JobHandle m_Job;
        private bool m_Allocated, m_Armed, m_Disabled, m_Resolved;
        private int m_Frame;
        private long m_Created, m_Deleted;
        private string m_LastLedger;
        private uint m_LastLedgerFrame;

        protected override void OnCreate()
        {
            base.OnCreate();
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<PrefabData>(isReadOnly: true);
            GetComponentLookup<ObjectData>(isReadOnly: true);
            GetComponentLookup<Relative>(isReadOnly: true);
            GetComponentLookup<Transform>(isReadOnly: false);
            GetComponentLookup<InterpolatedTransform>(isReadOnly: false);
            GetComponentLookup<CullingInfo>(isReadOnly: false);
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_JobItems = new NativeList<GearItem>(256, Allocator.Persistent);
            m_Allocated = true;
            Mod.Log.Info($"{nameof(SkiRiderGearSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Job.Complete();
            if (m_Allocated)
            {
                m_JobItems.Dispose();
                m_Allocated = false;
            }
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Job.Complete();
            m_Table.Clear();   // the gear died with the last world (never saved); entity indices are reused across loads
            m_JobItems.Clear();
            m_Skis = m_SkisCarry = m_Board = m_Poles = default;
            m_Resolved = m_Disabled = false;
            m_Armed = mode == GameMode.Game;
            m_Frame = 0;
            m_Created = m_Deleted = 0;
            m_LastLedger = null;
            m_LastLedgerFrame = 0;
            m_CostRing.Reset();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRiderGearSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            m_Job.Complete();
            if (!m_Armed || m_Disabled)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                if (!m_Resolved)
                    Resolve();
                if (m_Skis.Prefab == Entity.Null && m_SkisCarry.Prefab == Entity.Null && m_Board.Prefab == Entity.Null && m_Poles.Prefab == Entity.Null)
                    return;   // no gear prefab loaded: the ARMED line said so
                m_Frame++;
                Check();
                if (m_Frame % ScanEvery == 0)
                    Scan();
                if (m_Table.Count > 0)
                    Schedule();
                if (m_Frame % SummaryEveryFrames == 0)
                    Ledger();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                DropAll();
                m_FrameLines.Add($"!!! {nameof(SkiRiderGearSystem)} EXCEPTION — riders' gear off until the next load (the gear deleted):\n{e}");
            }
            m_CostRing.Add(SkiFrameCost.Ms(t0));
            foreach (string line in m_FrameLines)
                Mod.Log.Info(line);
            m_FrameLines.Clear();
        }

        // ================================================================ the table

        /// <summary>Every frame: a geared rider that left its carrier or anchor, went hidden or changed mode loses its gear; when it now
        /// wears gear elsewhere (boarding from the line) it gets the new set in the same frame.</summary>
        private void Check()
        {
            for (int i = m_Table.Count - 1; i >= 0; i--)
            {
                GearItem it = m_Table[i];
                if (m_Riders.GearModeNow(it.Body, it.Vehicle) == it.Mode)
                    continue;
                bool wears = m_Riders.GearRiderOf(it.Body, out GearRider now);
                if (wears && now.Mode == RiderGearRules.ModeCabin && it.Mode == RiderGearRules.ModeCabin)
                {
                    // From cabin to cabin at a mid station: the same skis go along
                    it.Vehicle = now.Vehicle;
                    m_Table.Set(i, it);
                    continue;
                }
                Remove(i);
                if (wears)
                    Add(now);
            }
        }

        /// <summary>Every ScanEvery frames: the full table. Riders that wear gear now and have none get it; geared riders that do not
        /// (the season closed, leaving) lose it.</summary>
        private void Scan()
        {
            m_Scan.Clear();
            m_Wanted.Clear();
            m_Riders.CopyGearRiders(m_Scan);
            foreach (GearRider r in m_Scan)
            {
                m_Wanted.Add(r.Body);
                if (m_Table.TryIndex(r.Body, out int i))
                {
                    GearItem it = m_Table[i];
                    if (it.Vehicle == r.Vehicle && it.Mode == r.Mode)
                        continue;
                    Remove(i);
                }
                Add(r);
            }
            for (int i = m_Table.Count - 1; i >= 0; i--)
                if (!m_Wanted.Contains(m_Table.KeyAt(i)))
                    Remove(i);
        }

        private void Add(GearRider r)
        {
            if (m_Table.Contains(r.Body))
                return;
            EntityManager em = EntityManager;
            uint hash = HashOf(r.Citizen, r.Body);
            byte board = r.Patrol ? SkiCarrierRules.BoardNone : SkiCarrierRules.BoardOf(hash);
            Transform pose = em.HasComponent<Transform>(r.Vehicle) ? em.GetComponentData<Transform>(r.Vehicle) : default;
            if (pose.m_Rotation.value.Equals(default(float4)))
                pose.m_Rotation = quaternion.identity;
            bool cabin = r.Mode == RiderGearRules.ModeCabin;   // the carry pair in a door holder or the board in the aisle; no poles
            LiftTypeDef gondola = cabin ? SkiCatalog.LiftById("gondola") : null;
            if (cabin && gondola == null)
                return;
            Entity gear = CreateGearOf(board != SkiCarrierRules.BoardNone ? m_Board : cabin ? m_SkisCarry : m_Skis, pose,
                SkiCarrierRules.GearSeedOf(hash, SkiCarrierRules.GearSaltSkisOrBoard));
            Entity poles = board == SkiCarrierRules.BoardNone && !cabin
                ? CreateGearOf(m_Poles, pose, SkiCarrierRules.GearSeedOf(hash, SkiCarrierRules.GearSaltPoles))
                : Entity.Null;
            if (gear == Entity.Null && poles == Entity.Null)
                return;
            m_Table.Add(r.Body, new GearItem
            {
                Body = r.Body, Vehicle = r.Vehicle, Gear = gear, Poles = poles, Mode = r.Mode, Board = board,
                Scale = BootWalkRules.CarryScale(AgeOf(r.Citizen)),
                Seats = cabin ? gondola.SeatsPerCarrier : 0, SeatTopM = cabin ? gondola.SeatTopM : 0f, SeatZM = cabin ? gondola.SeatZM : 0f,
            });
        }

        /// <summary>The skis or the board of a rider, Null for none.</summary>
        internal Entity GearOf(Entity body) => m_Table.TryIndex(body, out int i) ? m_Table[i].Gear : Entity.Null;

        /// <summary>Deletes item <paramref name="i"/>'s gear and drops it (the last item moves into its place).</summary>
        private void Remove(int i)
        {
            GearItem it = m_Table.RemoveAt(i);
            DeleteGear(it.Gear);
            DeleteGear(it.Poles);
        }

        private void DeleteGear(Entity gear)
        {
            if (gear == Entity.Null)
                return;
            m_Deleted++;   // counted even when someone else deleted it first: the ledger balances on what this system made
            EntityManager em = EntityManager;
            if (em.Exists(gear) && !em.HasComponent<Deleted>(gear))
                em.AddComponent<Deleted>(gear);
        }

        private void DropAll()
        {
            m_Job.Complete();
            for (int i = m_Table.Count - 1; i >= 0; i--)
                Remove(i);
        }

        /// <summary>The skier hash of SkiCarrierSystem (citizen based, so the same board and colors as on the runs, over reloads).</summary>
        private uint HashOf(Entity citizen, Entity body)
        {
            EntityManager em = EntityManager;
            if (citizen != Entity.Null && em.Exists(citizen) && em.HasComponent<Citizen>(citizen))
            {
                Citizen c = em.GetComponentData<Citizen>(citizen);
                return SkiCarrierRules.SkierHash(c.m_PseudoRandom, c.m_BirthDay);
            }
            return math.hash(new int2(body.Index, body.Version));
        }

        private byte AgeOf(Entity citizen)
        {
            EntityManager em = EntityManager;
            return citizen != Entity.Null && em.Exists(citizen) && em.HasComponent<Citizen>(citizen)
                ? (byte)em.GetComponentData<Citizen>(citizen).GetAge()
                : (byte)2;
        }

        // ================================================================ the gear prefabs (PrefabLookup.FindGear)

        private void Resolve()
        {
            m_Resolved = true;
            EntityQuery objects = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            GearPrefab FindGear(string name) => PrefabLookup.FindGear(m_Prefabs, objects, EntityManager, name);
            m_Skis = FindGear(SkiCarrierSystem.SkisPrefabName);
            m_SkisCarry = FindGear(SkiCarrierSystem.SkisCarryPrefabName);
            m_Board = FindGear(SkiCarrierSystem.BoardPrefabName);
            m_Poles = FindGear(SkiCarrierSystem.PolesPrefabName);
            string Found(GearPrefab g) => g.Prefab != Entity.Null ? "found" : "not loaded";
            m_FrameLines.Add(SkiLog.ArmedLine("Riders [gear]",
                $"Riders [gear]: ARMED — visible riders on fixed-grip and detachable chairs wear their skis or board (hanging {RiderGearRules.HangPitchDeg:F0} deg nose down on the triple, " +
                $"on the quad's foot bar) and hold their poles; riders in a lift line stand on them; gondola riders' skis stand in the door holders " +
                $"(boards in the aisle, no poles); the tram and a season-closed lift none; " +
                $"{SkiCarrierSystem.SkisPrefabName} {Found(m_Skis)}, {SkiCarrierSystem.SkisCarryPrefabName} {Found(m_SkisCarry)}, " +
                $"{SkiCarrierSystem.BoardPrefabName} {Found(m_Board)}, " +
                $"{SkiCarrierSystem.PolesPrefabName} {Found(m_Poles)}; never saved"));
        }

        /// <summary>One never-saved gear entity (LivePath), else Null; <paramref name="seed"/> picks its worn color.</summary>
        private Entity CreateGearOf(GearPrefab kind, Transform pose, ushort seed)
        {
            if (kind.Prefab == Entity.Null)
                return Entity.Null;
            EntityManager em = EntityManager;
            Entity gear;
            bool live = kind.Live.Valid;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                em.CreateEntity(live ? kind.Live : kind.Archetype, one);
                gear = one[0];
            }
            if (!live)
            {
                em.RemoveComponent<Static>(gear);
                em.AddComponent<Stopped>(gear);
                em.AddComponent<LivePath>(gear);
            }
            em.Set(gear, new PrefabRef(kind.Prefab));
            em.Set(gear, pose);
            em.Set(gear, new InterpolatedTransform(pose));
            em.Set(gear, new PseudoRandomSeed(seed));
            m_Created++;
            return gear;
        }

        // ================================================================ the pose

        private void Schedule()
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;
            m_JobItems.Clear();
            for (int i = 0; i < m_Table.Count; i++)
                m_JobItems.Add(m_Table[i]);
            var job = new PoseJob
            {
                Items = m_JobItems.AsArray(),
                Heights = heights,
                Exists = GetEntityStorageInfoLookup(),
                Relatives = GetComponentLookup<Relative>(true),
                Transforms = GetComponentLookup<Transform>(false),
                Interpolated = GetComponentLookup<InterpolatedTransform>(false),
                Culling = GetComponentLookup<CullingInfo>(false),
                LocalBounds = new Bounds3(new float3(-1.2f, -1.2f, -1.2f), new float3(1.2f, 1.4f, 1.6f)),
                BoardFlip = SkiStance.BoardFlip,
            };
            m_Job = job.Schedule(m_JobItems.Length, 32, Dependency);
            m_Terrain.AddCPUHeightReader(m_Job);
            Dependency = m_Job;
        }

        [BurstCompile]
        private struct PoseJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<GearItem> Items;
            [ReadOnly] public TerrainHeightData Heights;
            [ReadOnly] public EntityStorageInfoLookup Exists;
            [ReadOnly] public ComponentLookup<Relative> Relatives;
            [NativeDisableParallelForRestriction] public ComponentLookup<Transform> Transforms;
            [NativeDisableParallelForRestriction] public ComponentLookup<InterpolatedTransform> Interpolated;
            [NativeDisableParallelForRestriction] public ComponentLookup<CullingInfo> Culling;
            public Bounds3 LocalBounds;
            public bool BoardFlip;

            public void Execute(int index)
            {
                GearItem it = Items[index];
                if (!Exists.Exists(it.Vehicle) || !Exists.Exists(it.Body) || !Transforms.TryGetComponent(it.Vehicle, out Transform v) ||
                    !Relatives.TryGetComponent(it.Body, out Relative rel))
                    return;
                if (it.Mode == RiderGearRules.ModeLine || it.Mode == RiderGearRules.ModeBar)
                {
                    Transform body = ObjectUtils.LocalToWorld(v, rel.ToTransform());
                    if (it.Mode == RiderGearRules.ModeBar && it.Board != SkiCarrierRules.BoardNone && Sideways(v.m_Rotation, body.m_Rotation))
                        BarBoard(it, body.m_Position, math.mul(v.m_Rotation, new float3(0f, 0f, 1f)));
                    else
                        Line(it, body);
                    return;
                }
                if (it.Mode == RiderGearRules.ModeCabin)
                {
                    // the cabin body's frame (the rider's Relative is its seat there): the pair in its row's holder, or the board in the aisle
                    RiderGearRules.CabinGear(it.Board, rel.m_Position, it.Seats, it.SeatTopM, it.SeatZM, out float3 cp, out quaternion cr);
                    Write(it.Gear, v.m_Position + math.mul(v.m_Rotation, cp), math.mul(v.m_Rotation, cr));
                    return;
                }
                // a seat: the chair frame (the seat's Relative rotation is identity, SkiRiderSystem.Board)
                // the fixed-grip triple's hang varies per seat, rider and chair (three identical hangs read as clones); the quad's
                // skis rest on its foot bar and keep HangPitchDeg off it
                float hang = it.Mode == RiderGearRules.ModeFixedGrip
                    ? RiderGearRules.HangDeg(rel.m_Position.x, RiderGearRules.HangJitter(math.hash(new int2(it.Body.Index, it.Body.Version))), it.Scale,
                                             (math.hash(new int2(it.Vehicle.Index, it.Vehicle.Version)) & 1u) != 0u)
                    : RiderGearRules.HangPitchDeg;
                RiderGearRules.SeatGear(it.Mode, it.Board, BoardFlip, rel.m_Position, it.Scale, hang, out float3 gp, out quaternion gr);
                Write(it.Gear, v.m_Position + math.mul(v.m_Rotation, gp), math.mul(v.m_Rotation, gr));
                if (it.Poles != Entity.Null)
                {
                    RiderGearRules.SeatPoles(it.Mode, rel.m_Position, it.Scale, out float3 pp, out quaternion pr);
                    Write(it.Poles, v.m_Position + math.mul(v.m_Rotation, pp), math.mul(v.m_Rotation, pr));
                }
            }

            /// <summary>A boarder stands across the pull (SkiRiderSystem.StandOn). Without the stance's clip it faces uphill as a skier.</summary>
            private static bool Sideways(quaternion bar, quaternion body) =>
                math.abs(math.dot(math.mul(bar, new float3(1f, 0f, 0f)), math.mul(body, new float3(0f, 0f, 1f)))) > 0.7f;

            /// <summary>The board of a boarder on a T-bar: its middle under the body (<paramref name="at"/>), along the snow.</summary>
            private void BarBoard(in GearItem it, float3 at, float3 travel)
            {
                float3 fwd = math.normalizesafe(new float3(travel.x, 0f, travel.z), new float3(0f, 0f, 1f));
                float3 right = new float3(fwd.z, 0f, -fwd.x);
                float3 behind = at - fwd * RiderGearRules.BoardHalfLenM, ahead = at + fwd * RiderGearRules.BoardHalfLenM;
                float3 left = at - right * 0.5f, rightP = at + right * 0.5f;
                behind.y = TerrainUtils.SampleHeight(ref Heights, behind);
                ahead.y = TerrainUtils.SampleHeight(ref Heights, ahead);
                left.y = TerrainUtils.SampleHeight(ref Heights, left);
                rightP.y = TerrainUtils.SampleHeight(ref Heights, rightP);
                quaternion ground = RiderGearRules.GroundRotation(behind, ahead, left, rightP);
                Write(it.Gear, at + math.mul(ground, new float3(0f, RiderGearRules.GearClearM, 0f)),
                      math.mul(ground, quaternion.RotateY(SkiCarrierRules.BoardMeshYawRad(it.Board, BoardFlip))));
            }

            private void Line(in GearItem it, Transform body)
            {
                float3 fwd = math.mul(body.m_Rotation, new float3(0f, 0f, 1f));
                fwd = math.normalizesafe(new float3(fwd.x, 0f, fwd.z), new float3(0f, 0f, 1f));
                float3 right = new float3(fwd.z, 0f, -fwd.x);
                quaternion facing = quaternion.LookRotationSafe(fwd, math.up());
                float3 boot = body.m_Position + fwd * (RiderGearRules.StandBootZ * it.Scale);
                boot.y = TerrainUtils.SampleHeight(ref Heights, boot);
                bool deck = it.Mode != RiderGearRules.ModeBar && RiderGearRules.StandsOnDeck(body.m_Position.y, TerrainUtils.SampleHeight(ref Heights, body.m_Position));
                float3 behind = boot - fwd * RiderGearRules.SkiTailM, ahead = boot + fwd * RiderGearRules.SkiTipM;
                float3 left = boot - right * 0.5f, rightP = boot + right * 0.5f;
                behind.y = TerrainUtils.SampleHeight(ref Heights, behind);
                ahead.y = TerrainUtils.SampleHeight(ref Heights, ahead);
                left.y = TerrainUtils.SampleHeight(ref Heights, left);
                rightP.y = TerrainUtils.SampleHeight(ref Heights, rightP);
                if (deck)
                    behind.y = ahead.y = left.y = rightP.y = body.m_Position.y;   // the load deck is level, whatever the terrain under it does
                quaternion ground = RiderGearRules.GroundRotation(behind, ahead, left, rightP);
                if (deck || it.Mode == RiderGearRules.ModeBar)
                    boot.y = body.m_Position.y;   // the bar holds the feet on the drawn snow, which lies over the terrain
                RiderGearRules.LineGear(it.Board, BoardFlip, boot, ground, out float3 gp, out quaternion gr);
                Write(it.Gear, gp, gr);
                if (it.Poles != Entity.Null)
                {
                    float cross = SkiCarrierRules.CrossSlope(SkiCarrierRules.TerrainNormal(behind, ahead, left, rightP), fwd);
                    RiderGearRules.LinePoles(boot, facing, cross, out float3 pp, out quaternion pr);
                    Write(it.Poles, pp, pr);
                }
            }

            private void Write(Entity e, float3 pos, quaternion rot) =>
                GearPose.Write(ref Transforms, ref Interpolated, ref Culling, LocalBounds, e, pos, rot);
        }

        // ================================================================ the ledger

        private void Count(out int fg, out int dq, out int line, out int cabin, out int skis, out int boards, out int poles, out int held, out int missing)
        {
            fg = dq = line = cabin = skis = boards = poles = held = missing = 0;
            EntityManager em = EntityManager;
            for (int i = 0; i < m_Table.Count; i++)
            {
                GearItem it = m_Table[i];
                if (it.Mode == RiderGearRules.ModeFixedGrip)
                    fg++;
                else if (it.Mode == RiderGearRules.ModeDetachable)
                    dq++;
                else if (it.Mode == RiderGearRules.ModeCabin)
                    cabin++;
                else
                    line++;
                foreach (Entity g in new[] { it.Gear, it.Poles })
                {
                    if (g == Entity.Null)
                        continue;
                    held++;
                    if (!em.Exists(g) || em.HasComponent<Deleted>(g))
                        missing++;
                }
                if (it.Gear != Entity.Null)
                {
                    if (it.Board == SkiCarrierRules.BoardNone)
                        skis++;
                    else
                        boards++;
                }
                if (it.Poles != Entity.Null)
                    poles++;
            }
        }

        private void Ledger()
        {
            Count(out int fg, out int dq, out int line, out int cabin, out int skis, out int boards, out int poles, out int held, out int missing);
            int leaked = RiderGearRules.Leaked(m_Created, m_Deleted, held);
            string counts = $"{m_Table.Count} riders geared (triple {fg}, quad {dq}, gondola {cabin}, line {line}); gear entities {held} held " +
                            $"({skis} skis, {boards} boards, {poles} poles), {missing} missing, made {m_Created} / deleted {m_Deleted} this load, leaked {leaked}";
            // the same counts with no rider geared, or on the same sim frame (paused): no repeat
            if (counts == m_LastLedger && (m_Table.Count == 0 || m_Simulation.frameIndex == m_LastLedgerFrame))
                return;
            m_LastLedger = counts;
            m_LastLedgerFrame = m_Simulation.frameIndex;
            m_CostRing.Percentiles(out double p50, out double p95, out double max);
            m_FrameLines.Add($"Riders [gear]: {counts}; cost p50 {p50:F3} / p95 {p95:F3} / max {max:F3} ms, at frame {m_Simulation.frameIndex}");
        }

        /// <summary>Dev (bridge op skier ridergear): the ledger as JSON.</summary>
        public string DevRead()
        {
            m_Job.Complete();
            Count(out int fg, out int dq, out int line, out int cabin, out int skis, out int boards, out int poles, out int held, out int missing);
            m_CostRing.Percentiles(out double p50, out double p95, out double max);
            var sb = new StringBuilder();
            sb.Append('{');
            sb.Append($"\"armed\":{(m_Armed ? "true" : "false")},\"disabled\":{(m_Disabled ? "true" : "false")},");
            sb.Append($"\"riders\":{m_Table.Count},\"fixedGrip\":{fg},\"detachable\":{dq},\"gondola\":{cabin},\"line\":{line},");
            sb.Append($"\"skis\":{skis},\"boards\":{boards},\"poles\":{poles},\"held\":{held},\"missing\":{missing},");
            sb.Append($"\"created\":{m_Created},\"deleted\":{m_Deleted},\"leaked\":{RiderGearRules.Leaked(m_Created, m_Deleted, held)},");
            sb.Append(string.Format(CultureInfo.InvariantCulture, "\"costP50\":{0:F4},\"costP95\":{1:F4},\"costMax\":{2:F4},", p50, p95, max));
            sb.Append($"\"frame\":{m_Simulation.frameIndex}");
            sb.Append('}');
            return sb.ToString();
        }
    }
}
