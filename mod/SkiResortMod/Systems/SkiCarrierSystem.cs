// SkiCarrierSystem (1.1 S1a, PLAN-1.1 "S1a Carriers on an abstract spine", DECISIONS 705 / 708): real citizens ski down. A skier rides an
// invisible ski carrier (SkiSkierCarrierA, kind 6) that a Burst job moves along a spine (ISpineSource: arc length -> plan position,
// tangent, half width). Wave 1 backs the spine with the GroomerCenterline of each bound run (T2a's trails replace it at the wave merge).
// The pure rules (lines across the width, S-turns, the lean, the time budget, the packed spine) are SkiCarrierRules.cs, host-tested
// (tests/LiftBatch SC-1..SC-11, SC-P).
//
// Life of a skier:
//   top     L1 calls TopHandoff for a rider whose chair reached the top station. The skier's skill, tier and line come from its citizen
//           hash (Citizen.m_PseudoRandom, m_BirthDay: saved by vanilla), its age group and, for a resident who took lessons, SkiAbility (S2,
//           SkiCarrierSystem.Ability.cs; the skill is frozen on the carrier's m_Aux for the run); a run whose spine starts within
//           GlideMaxM of the station is picked by band and weight (SkiRunGraphRules.PickTop). A carrier is created at the rider's composed pose with
//           SkiCustodyVehicle(kind 6, m_Host = the run), then L1's HandOff moves the rider onto it (one Set, RidePassengerAnimation
//           = the stance below). No run: false, L1 releases the rider at the top (its default).
//           T317: another lift's base within 150 m of the top (a stacked lift) is a top transfer: PickTop weighs it against the
//           top's runs, and the skier glides on its carrier straight to that lift's line (PhaseTransfer, SkiCarrierSystem.Graph.cs).
//   down    the job glides from the unload point to the run, skis the line (its own lane and turns, leaning INTO the turn by the sideways
//           acceleration only, the tier cap, 32 deg at most) and writes Transform, InterpolatedTransform and the culling bounds.
//   bottom  near the end the time budget decides (SkiCarrierRules.AtBottom: Leisure.m_LastPossibleFrame vs a lap estimate, the bottom
//           lift accepting riders). Another lap: a lead-out to the line gate of the base station within BottomReachM of the run's end,
//           then L1's TakeIntoLine. Home: L1's ReleaseFromCarrier (the station's walk lanes, else the nearest walk lane).
//   retire  the empty carrier is deleted the next frame, after checking that its skier no longer sits in it.
// Custody rules (PIPELINE "custody", never broken here): the seat is L1's vanilla boarding; a carrier is never deleted while a creature
// sits in it; every exit goes through L1 (EngagedInActivity removed); Exists and not Deleted before every touch; every carrier carries
// SkiCustodyVehicle with m_Host set; positions of off-screen riders are composed (parent Transform x Relative), never their own Transform.
// The matrix row (SkiCustodyRules.DecideSki): a carrier Deleted while its run stands -> a new carrier at the same arc, one Set (Hold);
// with Delete all -> release. The run removed -> into the bottom lift's line (Hold), released with Delete all. A run edit -> the skier
// is re-projected on the new spine. A lift removed, closed or out of power -> nothing on the run; at the end the lift takes no riders and
// the skier goes home. Save / load: vanilla saves carrier + rider; adoption rebuilds the state from the carrier's Transform and m_Host.
// Stance (decompile 1.7.0f1): a ride passenger with RidePassengerAnimation Standing plays the clip whose prop ID is the parent prefab's
// ActivityLocationElement[0].m_PropID (ObjectInterpolateSystem.GetPropID :4807, RelativeObjectSystem :307-370). At load this system writes
// the e-scooter prop ID (found by clip name, "ElectricScooter") on the SkiSkierCarrierA prefab: skiers stand like an e-scooter rider
// (DECISIONS 708). Side effect: L1's holding-anchor riders (Standing) take the same stance; line riders (WaitingAccess) do not.
// Stance (DECISIONS 718): every rider activity write goes through SkiStance.ActivityFor(line.Board): skiers Squats (pinned + blended by
// SkiRiderComposeSystem), boarders the relabeled glide clip (relabeled in SetUpPrefab, once per load). The e-scooter prop ID above stays on
// the prefab for L1's Standing anchor riders. The bridge op `skier pose` overrides the values until the next load (SkiCarrierSystem.Stance.cs).
// Body frame (SkiCarrierRules.BodyRotation): the carrier origin is the boot midpoint on the snow. The carrier (so the rider) turns about it:
// heading + roll (the lean plus the cross slope, at most 32 deg: StackRoll), then BodySlopeShare of the slope pitch + ForwardTiltDeg about
// the side axis, then a boarder's side-on yaw. The stack (skis or board and their rider) is lifted by BoardLift (at most 0.03 m) when
// the gear is edged (the skis since the wave-1 merge, DECISIONS 724).
// BoarderShare of the riders board (SkiCarrierRules.BoardOf, from the citizen hash: nothing saved), GoofyShare of those goofy.
// Gear: SkiSkierSkis (skiers) or SkiSkierBoard (boarders), when loaded, one never-saved entity per carrier (LivePath) posed in the ski
// frame (SkiCarrierRules.GearAxes: on the terrain normal from four probes, edged by the lean the cross slope leaves; the board yawed per
// role). SkiSkierPoles (skiers) in the BODY frame, since the hands move with the body. Each gear entity gets a PseudoRandomSeed from the
// rider hash (SkiLine.GearSeed / PoleSeed), so its worn color is the rider's own and the same after a reload. Object prefab names without
// a letter: a re-export only repoints their meshes. A missing prefab is logged once per load and that gear is skipped.
// Phase: Modification4B, AFTER SkiRiderSystem (its TopHandoff runs inside it) and BEFORE SkiCustodyHeal (Mod.cs). Main thread: events,
// handoffs, structural changes (rare). Per frame: one IJobParallelFor over the carriers on Dependency, terrain heights as a CPU reader.
// Hook for T3: SkierCounts(run) gives skiers per SegmentM segment of a run.
// S1b (PLAN-1.1 "S1b Run graph on trails", SkiCarrierSystem.Graph.cs): the spines come from the trails' own points (a trail), a bowl's fall
// lines (TrailSystem.LinesOf: one spine per line, entry in the top band, all ending at the exit) or the 1.0.x run area's centerline (above);
// the run graph (SkiRunGraphRules) chains a run's end to a lift base, another run or a run-out, the skier picks by ability and by "leads back
// to a lift", the real per-segment traffic goes to TrailSnowSystem.SetTraffic, a run whose end leads nowhere is named in the hub
// (RunLive.runEnd) and in the "Skiers [graph]" line. A chain keeps the skier on its carrier (no seat change): only the carrier's m_Host moves to
// the next run, so a load adopts it on the run it skis.
// LOG DISCIPLINE: "Skiers" lines: created, the stance and gear lines once per load, ARMED + adoption per load, one line per removal
// event, a summary of handoffs every 4096 frames while skiers ski, the graph line when its counts change, an EXCEPTION line that disables
// the system for the load.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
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
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;
using Purpose = Colossal.Serialization.Entities.Purpose;   // Game.Citizens has a Purpose too

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem : GameSystemBase
    {
        /// <summary>The gear object prefabs (A1, DECISIONS 718). The meshes are lettered (SkiSkierSkisA Mesh); these names are not.</summary>
        internal const string SkisPrefabName = "SkiSkierSkis", SkisCarryPrefabName = "SkiSkierSkisCarry", BoardPrefabName = "SkiSkierBoard", PolesPrefabName = "SkiSkierPoles";

        /// <summary>One resolved gear prefab.</summary>
        private struct GearPrefab
        {
            public Entity Prefab;
            public EntityArchetype Archetype;
            /// <summary>r84: Archetype without Static, with Stopped and LivePath: the gear entity in one structural change (CreateGearOf).</summary>
            public EntityArchetype Live;
        }

        private const float NearEndM = 45f;           // decide the bottom this far before the run's end (the slow-down ramp is RampM)
        private const float EntryAboveStationM = 15f; // a run start higher than the top station plus this is not reachable from it
        private const int AdoptWaitFrames = 1800;     // the catalog's first rebuild and the spines of a load: thirty seconds at most
        private const int CostSamples = 600;
        private const int SummaryEveryFrames = 4096;

        private const byte FlagNearEnd = 1, FlagAtEnd = 2, FlagLost = 4, FlagGone = 8;
        // S1b: PhaseChain = at the end, onto the next run (NextSpine at NextEntry); PhaseHomeOut = a run-out to a base, released there.
        // T317: PhaseTransfer = a top transfer: a straight glide from the unload point to another lift's line gate (Path.GlideFrom ->
        // Path.OutTo over Path.OutLen, s from 0), Base = that lift's base station (the carrier's m_Host), From = the top it left.
        private const byte PhaseSki = 0, PhaseLeadOut = 1, PhaseHome = 2, PhaseChain = 3, PhaseHomeOut = 4, PhaseTransfer = 5;

        /// <summary>One packed spine in the native arrays.</summary>
        private struct SpineSlice
        {
            public int Offset, Count;
            public float Step;
        }

        /// <summary>One ski carrier and its skier (job-visible).</summary>
        private struct CarrierState
        {
            public Entity Carrier, Body, Run, Gear, Poles, Base;   // Gear: skis or board
            public int Slice;            // the spine slice, -1 = none (held still)
            public int SpineId;          // S1b: the spine (Spine.Id) it skis; a bowl has one per fall line
            public int NextSpine;        // S1b: PhaseChain's next spine and its entry arc
            public float NextEntry;
            public byte Hops;            // S1b: runs chained since the lift (SkiRunGraphRules.MaxHops)
            public int GoneFrames;       // S1b: frames since its run left (waiting for a successor: a split, a conversion)
            public Entity From;          // T317: a transfer's top station (Null after a load)
            public float CruiseMps;      // T317: a transfer's cruise speed (SkiCarrierRules.TransferCruiseMps)
            public int Skill;            // S2: the skier's skill frozen at the handoff (SkiAbilityRules points; also the carrier's m_Aux - 1)
            public float S;
            public SkiPath Path;
            public SkiLine Line;
            public byte Flags, Phase, Decided;
            public float3 LastPos, LastUp;
            public float2 Prev1, Prev2;  // the two positions written before LastPos (dev lean check)
            // r18 PhaseWalk (SkiCarrierSystem.BootWalk.cs): the walk path (S = meters walked), to the line or home, the frame a home
            // walker is released at its lodge (From) and the carry height scale (a child's shoulder)
            public WalkPath Walk;
            public byte WalkKind;
            public uint HomeAt;
            public float CarryScale;
            public float Pace;           // m/s: WalkMps, slower when the path came out shorter than planned (BootWalkRules.PaceFor)
        }

        /// <summary>The Burst twin of UniformSpine over the packed native arrays (same Locate, same interpolation).</summary>
        private struct PackedSpine : ISpineSource
        {
            public NativeArray<float2> Pos, Tan;
            public NativeArray<float> Half;
            public int Offset, Count;
            public float Step;

            public float LengthM => Count < 2 ? 0f : Step * (Count - 1);

            public void Sample(float s, out float2 position, out float2 tangent, out float halfWidthM)
            {
                if (Count < 2)
                {
                    position = Count > 0 ? Pos[Offset] : float2.zero;
                    tangent = new float2(0f, 1f);
                    halfWidthM = Count > 0 ? Half[Offset] : 0f;
                    return;
                }
                SkiCarrierRules.Locate(s, Step, Count, LengthM, out int i, out float t);
                int a = Offset + i;
                position = math.lerp(Pos[a], Pos[a + 1], t);
                tangent = math.normalizesafe(math.lerp(Tan[a], Tan[a + 1], t), SpineMath.Tangent(Pos[a], Pos[a + 1]));
                halfWidthM = math.lerp(Half[a], Half[a + 1], t);
            }
        }

        [BurstCompile]
        private struct MoveJob : IJobParallelFor
        {
            public NativeArray<CarrierState> States;
            [ReadOnly] public NativeArray<float2> Pos, Tan;
            [ReadOnly] public NativeArray<float> Half;
            [ReadOnly] public NativeArray<SpineSlice> Slices;
            [ReadOnly] public TerrainHeightData Heights;
            [ReadOnly] public EntityStorageInfoLookup Exists;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public ComponentLookup<CurrentVehicle> Vehicles;
            [NativeDisableParallelForRestriction] public ComponentLookup<Transform> Transforms;
            [NativeDisableParallelForRestriction] public ComponentLookup<InterpolatedTransform> Interpolated;
            [NativeDisableParallelForRestriction] public ComponentLookup<CullingInfo> Culling;
            public Bounds3 LocalBounds;
            public float DtS;
            public float NearEnd;
            public float TiltRad, SlopeShare, BoardYawDeg;
            public bool BoardFlip;
            // r18 the boot walk's carry (body frame): skis, a regular board, a goofy board
            public float3 SkisCarry, BoardCarry;
            public quaternion SkisCarryRot, RegularCarryRot, GoofyCarryRot;

            public void Execute(int index)
            {
                CarrierState c = States[index];
                if (!Exists.Exists(c.Carrier) || Deleteds.HasComponent(c.Carrier))
                {
                    c.Flags |= FlagGone;
                    States[index] = c;
                    return;
                }
                if (!Exists.Exists(c.Body) || Deleteds.HasComponent(c.Body) || !Vehicles.TryGetComponent(c.Body, out CurrentVehicle cv) ||
                    cv.m_Vehicle != c.Carrier)
                {
                    c.Flags |= FlagLost;
                    States[index] = c;
                    return;
                }
                if ((c.Flags & FlagAtEnd) != 0)
                    return;   // parked at the end
                if (c.Phase == PhaseWalk)
                {
                    Walk(ref c);
                    States[index] = c;
                    return;
                }
                SkiPose p;
                if (c.Phase == PhaseTransfer)
                {
                    // T317: a straight glide or skate from the unload point to the other lift's line gate, no spine
                    SkiPose at = SkiCarrierRules.TransferPose(c.Path, c.S, c.CruiseMps);
                    float st = SkiCarrierRules.Advance(c.S, DtS, at);
                    if (st >= c.Path.OutLen)
                    {
                        st = c.Path.OutLen;
                        c.Flags |= FlagAtEnd;
                    }
                    p = SkiCarrierRules.TransferPose(c.Path, st, c.CruiseMps);
                    c.S = st;
                }
                else
                {
                    if (c.Slice < 0)
                        return;   // no spine: held still until the main thread decides
                    SpineSlice slice = Slices[c.Slice];
                    var spine = new PackedSpine { Pos = Pos, Tan = Tan, Half = Half, Offset = slice.Offset, Count = slice.Count, Step = slice.Step };
                    SkiPose here = SkiCarrierRules.Pose(ref spine, c.Line, c.Path, c.S);
                    float s = SkiCarrierRules.Advance(c.S, DtS, here);
                    if (s >= c.Path.Finish)
                    {
                        s = c.Path.Finish;
                        c.Flags |= FlagAtEnd;
                    }
                    if (c.Decided == 0 && s >= c.Path.SEnd - NearEnd)
                        c.Flags |= FlagNearEnd;
                    p = SkiCarrierRules.Pose(ref spine, c.Line, c.Path, s);
                    c.S = s;
                }
                float3 pos = new float3(p.Position.x, 0f, p.Position.y);
                pos.y = TerrainUtils.SampleHeight(ref Heights, pos);
                float3 fwd = new float3(p.Heading.x, 0f, p.Heading.y);
                float3 behind = pos - fwd * SkiCarrierRules.SlopeProbeM, ahead = pos + fwd * SkiCarrierRules.SlopeProbeM;
                behind.y = TerrainUtils.SampleHeight(ref Heights, behind);
                ahead.y = TerrainUtils.SampleHeight(ref Heights, ahead);
                // The cross slope: two more probes across the heading. The whole stack rolls with it plus the lean (clamped at 32 deg);
                // the gear lies on the terrain normal, edged by what is left of the lean.
                float3 rightH = new float3(fwd.z, 0f, -fwd.x);
                float3 left = pos - rightH * SkiCarrierRules.SlopeProbeM, right = pos + rightH * SkiCarrierRules.SlopeProbeM;
                left.y = TerrainUtils.SampleHeight(ref Heights, left);
                right.y = TerrainUtils.SampleHeight(ref Heights, right);
                float3 normal = SkiCarrierRules.TerrainNormal(behind, ahead, left, right);
                float crossRad = SkiCarrierRules.CrossSlope(normal, fwd);
                float roll = SkiCarrierRules.StackRoll(p.LeanRad, crossRad);
                byte board = c.Line.Board;
                pos += normal * SkiCarrierRules.BoardLift(roll - crossRad);   // skis or board off the snow along its normal; the rider moves with them
                quaternion rot = SkiCarrierRules.BodyRotation(fwd, SkiCarrierRules.RollUp(fwd, roll), SkiCarrierRules.SlopeDown(behind, ahead), SlopeShare,
                    board == SkiCarrierRules.BoardNone ? TiltRad : math.radians(SkiCarrierRules.BoardTiltDeg), SkiCarrierRules.BoardYawRad(board, BoardYawDeg));
                Write(c.Carrier, pos, rot);
                if (c.Gear != Entity.Null && Exists.Exists(c.Gear) && !Deleteds.HasComponent(c.Gear))
                {
                    SkiCarrierRules.GearAxes(behind, ahead, normal, roll - crossRad, out float3 skiFwd, out float3 skiUp);
                    quaternion gearRot = quaternion.LookRotationSafe(skiFwd, skiUp);
                    if (board != SkiCarrierRules.BoardNone)
                        gearRot = math.mul(gearRot, quaternion.RotateY(SkiCarrierRules.BoardMeshYawRad(board, BoardFlip)));
                    Write(c.Gear, pos, gearRot);
                }
                if (c.Poles != Entity.Null && Exists.Exists(c.Poles) && !Deleteds.HasComponent(c.Poles))
                    Write(c.Poles, pos, rot);   // the body frame: the grips stay in the hands
                c.Prev2 = c.Prev1;
                c.Prev1 = c.LastPos.xz;
                c.LastPos = pos;
                c.LastUp = p.Up;
                States[index] = c;
            }

            /// <summary>r18 PhaseWalk: walking pace along the walk path, upright on the terrain; the gear in the carry pose.</summary>
            private void Walk(ref CarrierState c)
            {
                float s = c.S + DtS * c.Pace;
                if (s >= c.Walk.Length)
                {
                    s = c.Walk.Length;
                    c.Flags |= FlagAtEnd;
                }
                BootWalkRules.PoseAt(c.Walk, s, out float2 at, out float2 heading);
                float3 pos = new float3(at.x, 0f, at.y);
                pos.y = TerrainUtils.SampleHeight(ref Heights, pos);
                quaternion rot = quaternion.LookRotationSafe(new float3(heading.x, 0f, heading.y), math.up());
                Write(c.Carrier, pos, rot);
                if (c.Gear != Entity.Null && Exists.Exists(c.Gear) && !Deleteds.HasComponent(c.Gear))
                {
                    byte board = c.Line.Board;
                    float3 off = (board == SkiCarrierRules.BoardNone ? SkisCarry : BoardCarry) * c.CarryScale;
                    quaternion carry = board == SkiCarrierRules.BoardNone ? SkisCarryRot : board == SkiCarrierRules.BoardRegular ? RegularCarryRot : GoofyCarryRot;
                    Write(c.Gear, pos + math.mul(rot, off), math.mul(rot, carry));
                }
                c.S = s;
                c.Prev2 = c.Prev1;
                c.Prev1 = c.LastPos.xz;
                c.LastPos = pos;
                c.LastUp = math.up();
            }

            private void Write(Entity e, float3 pos, quaternion rot)
            {
                if (!Transforms.HasComponent(e))
                    return;
                var t = new Transform(pos, rot);
                Transforms[e] = t;
                if (Interpolated.HasComponent(e))
                    Interpolated[e] = new InterpolatedTransform(t);
                if (Culling.TryGetComponent(e, out CullingInfo ci))
                {
                    ci.m_Bounds = ObjectUtils.CalculateBounds(pos, rot, LocalBounds);
                    Culling[e] = ci;
                }
            }
        }

        private const byte SourceArea = 0, SourceTrail = 1, SourceBowl = 2;

        /// <summary>One run of the catalog (a 1.0.x run area, a trail or a bowl) and its spines (managed side).</summary>
        private sealed class RunEntry
        {
            public Entity Run;
            public string Name;
            public float2[] Outline;     // the catalog's array: a new reference = the outline moved (the trail, the mask)
            public float2 TopXZ;
            public sbyte Band;
            public bool Open = true;     // the player's open flag (catalog row): a closed run takes no skiers (S1b)
            public bool Owed, Seen;
            public byte Source;          // SourceArea / SourceTrail / SourceBowl
            public Entity TrailSource;   // SkiTrail.m_Source (a converted run's old area), Null otherwise
            public RunFeatures Features;
            public readonly List<Spine> Spines = new List<Spine>();   // empty: no spine (the centerline failed, a bowl with no line)
        }

        /// <summary>One spine of a run (managed side): the run's centerline or trail spine, or one fall line of a bowl.</summary>
        private sealed class Spine
        {
            public int Id;
            public RunEntry Owner;
            public int Line;             // a bowl's fall line index, else 0
            public UniformSpine U;       // Pos == null: no spine
            public SpineBounds Bounds;   // r84: U's chunk boxes (SpineNearest), built with U; null = the full scan
            public float Length, UsableRef;
            public int Slice = -1;
            // trails (S1b traffic): the spine runs against the points when Reversed; the trail's own length and T3's segments
            public bool Reversed;
            public float TrailLengthM;
            public int Segments;
            public float[] SegCapacity;  // comfortable skiers at once per segment (SkiRunGraphRules.SegmentCapacity)
            public double[] Acc;         // skier-frames per segment since the last push, and the frames they cover
            public double AccFrames;
            public float[] Load;         // the last load pushed (smoothed)
            // the graph (SkiCarrierSystem.Graph.cs)
            public int Graph = -1;       // index into m_GraphRuns, -1 = not in the graph yet
            public bool Reach = true;    // its end leads back to a lift (true until the first graph)
            public bool Reachable;       // a lift top or a reachable run's end leads onto it

            public Entity Run => Owner.Run;
            public string Name => Owner.Name;
            public sbyte Band => Owner.Band;
            public float2[] Outline => Owner.Outline;
        }

        private struct Candidate
        {
            public Spine Spine;
            public float SEntry;
        }

        private SimulationSystem m_Simulation;
        private RenderingSystem m_Rendering;
        private TerrainSystem m_Terrain;
        private PrefabSystem m_Prefabs;
        private SkiRiderSystem m_Riders;
        private SkiRunCatalogSystem m_Catalog;
        private TrailSystem m_Trails;
        private TrailSnowSystem m_TrailSnow;
        private EntityQuery m_Seated, m_Marked, m_DeletedMarked;

        private NativeList<CarrierState> m_States;
        private NativeList<float2> m_Pos, m_Tan;
        private NativeList<float> m_Half;
        private NativeList<SpineSlice> m_Slices;
        private JobHandle m_Job;
        private bool m_Allocated;

        private readonly List<RunEntry> m_RunList = new List<RunEntry>();
        private readonly Dictionary<Entity, RunEntry> m_Runs = new Dictionary<Entity, RunEntry>();
        private readonly List<Spine> m_Spines = new List<Spine>();            // every live spine (rebuilt with the run list)
        private readonly Dictionary<int, Spine> m_SpineById = new Dictionary<int, Spine>();
        private int m_NextSpineId = 1;
        private readonly Dictionary<Entity, List<Candidate>> m_TopCache = new Dictionary<Entity, List<Candidate>>();   // open runs only
        // r14 (perf): every spine that starts at a top station, open or not (StartsAtTop). A closure or an opening only refilters it
        // (m_TopCache); only a spine, lift or terrain change (a geometry build) clears it.
        private readonly Dictionary<Entity, List<Candidate>> m_TopReach = new Dictionary<Entity, List<Candidate>>();
        private readonly List<RideLoop> m_Lifts = new List<RideLoop>();
        private readonly List<(Entity Carrier, Entity Body, Entity Gear, Entity Poles)> m_Retire = new List<(Entity, Entity, Entity, Entity)>();
        private readonly List<sbyte> m_BandScratch = new List<sbyte>();
        private readonly List<bool> m_ReachScratch = new List<bool>();
        private readonly Func<Entity, Entity, bool> m_Handoff;

        private Entity m_CarrierPrefab;
        private GearPrefab m_Skis, m_SkisCarry, m_Board, m_PolesPrefab;
        private bool m_Armed, m_Disabled, m_DrainOwed, m_AdoptPending, m_StanceDone, m_GearResolved, m_AnyOwed, m_RepackOwed;
        private long m_SyncedRebuilds = -1;
        private int m_LiftsRev = int.MinValue, m_Frame, m_AdoptFrames;
        private double m_LastTimeS = -1.0;
        private readonly double[] m_Cost = new double[CostSamples];
        private int m_CostCount, m_CostNext;
        // r8 perf: the OnUpdate sections of the "Skiers [cost] spike" line and the "sections" of skier read (SkiFrameCost)
        private const int SecPrefab = 0, SecRetire = 1, SecSpines = 2, SecAdopt = 3, SecEvents = 4, SecSchedule = 5, SecLog = 6, SecRoutes = 7;
        private readonly SkiFrameCost m_Sections = new SkiFrameCost("Skiers", "prefab", "retire", "spines", "adopt", "events", "schedule", "log", "routes");
        private string m_StanceLine = "-";

        // dev (bridge op "skier")
        private bool m_DevEndless, m_DevSyncTiming;
        private double m_JobMs;

        // counters this load
        private int m_Started, m_NoRun, m_Laps, m_Home, m_LineFail, m_Lost, m_Gone, m_Held, m_ReleasedEvent, m_HostLine, m_HostReleased,
            m_Reprojected, m_Adopted, m_AdoptReleased, m_Retired, m_SpineBuilds, m_SpineFails;

        public SkiCarrierSystem()
        {
            m_Handoff = OnTopHandoff;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_TrailSnow = World.GetOrCreateSystemManaged<TrailSnowSystem>();
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();   // r18: the boot walk's route obstacles
            m_Water = World.GetOrCreateSystemManaged<WaterSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Seated = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_Marked = GetEntityQuery(ComponentType.ReadOnly<SkiCustodyVehicle>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_DeletedMarked = GetEntityQuery(ComponentType.ReadOnly<SkiCustodyVehicle>(), ComponentType.ReadOnly<Deleted>());
            m_States = new NativeList<CarrierState>(256, Allocator.Persistent);
            m_Pos = new NativeList<float2>(4096, Allocator.Persistent);
            m_Tan = new NativeList<float2>(4096, Allocator.Persistent);
            m_Half = new NativeList<float>(4096, Allocator.Persistent);
            m_Slices = new NativeList<SpineSlice>(64, Allocator.Persistent);
            m_Allocated = true;
            Mod.Log.Info($"{nameof(SkiCarrierSystem)} created");
        }

        protected override void OnDestroy()
        {
            try
            {
                m_Job.Complete();
                if (m_Allocated)
                {
                    m_States.Dispose();
                    m_Pos.Dispose();
                    m_Tan.Dispose();
                    m_Half.Dispose();
                    m_Slices.Dispose();
                    m_Allocated = false;
                }
            }
            catch (Exception)
            {
                // teardown never throws
            }
            base.OnDestroy();
        }

        /// <summary>Never throws (GameSystemBase disables a system whose OnGamePreload throws). ClearSystem destroys the carriers' and the
        /// gear's entities on a load; the state is forgotten here.</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                m_Job.Complete();
                ForgetAll();
                SkiStance.ResetForLoad(EntityManager);   // stance spike (dev): relabels back, config off
                if (mode == GameMode.Game)
                {
                    StartRouteWarm();   // r81: the boot walk route path compiled on a worker during the loading screen (SkiCarrierSystem.RouteWarm.cs)
                    StartPlayWarm();    // r84: the load, graph and top handoff paths, the same way (SkiCarrierSystem.PlayWarm.cs)
                }
            }
            catch (Exception)
            {
                // the next load re-arms
            }
            m_Armed = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Job.Complete();
            ForgetAll();
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_DrainOwed = false;
            m_AdoptPending = m_Armed;
            m_Riders.TopHandoff = m_Armed ? m_Handoff : null;
            m_HomePractice = m_HomePractice ?? NotePractice;
            m_Riders.HomePractice = m_Armed ? m_HomePractice : null;   // T335: a family's way home keeps each member's practice day
            ArmBootWalk(m_Armed);   // r18: the boot walk hooks (SkiCarrierSystem.BootWalk.cs)
            if (m_Armed)
                SkiLog.Armed("Skiers", "Skiers: ARMED — skiers ski down the runs from the lift tops on ski carriers (S1a: run centerline spines); " +
                             $"ability mix {SkiCarrierRules.MixCumulative[0]:F2}/{SkiCarrierRules.MixCumulative[1]:F2}/{SkiCarrierRules.MixCumulative[2]:F2}/1, " +
                             $"lean caps {SkiCarrierRules.LeanCapDeg[0]}/{SkiCarrierRules.LeanCapDeg[1]}/{SkiCarrierRules.LeanCapDeg[2]}/{SkiCarrierRules.LeanCapDeg[3]} deg");
        }

        private void ForgetAll()
        {
            if (m_Allocated)
            {
                m_States.Clear();
                m_Pos.Clear();
                m_Tan.Clear();
                m_Half.Clear();
                m_Slices.Clear();
            }
            m_RunList.Clear();
            m_Runs.Clear();
            m_Spines.Clear();
            m_SpineById.Clear();
            m_NextSpineId = 1;
            ForgetGraph();
            m_TopCache.Clear();
            m_TopReach.Clear();
            m_Lifts.Clear();
            m_Retire.Clear();
            m_CarrierPrefab = Entity.Null;
            m_Skis = m_Board = m_PolesPrefab = default;
            m_StanceDone = m_GearResolved = m_AnyOwed = m_RepackOwed = false;
            m_SyncedRebuilds = -1;
            m_LiftsRev = int.MinValue;
            m_Frame = m_AdoptFrames = 0;
            m_LastTimeS = -1.0;
            m_CostCount = m_CostNext = 0;
            m_Sections.Reset();
            m_DevEndless = m_DevSyncTiming = false;
            m_JobMs = 0;
            m_Started = m_NoRun = m_Laps = m_Home = m_LineFail = m_Lost = m_Gone = m_Held = m_ReleasedEvent = m_HostLine = m_HostReleased = 0;
            m_Reprojected = m_Adopted = m_AdoptReleased = m_Retired = m_SpineBuilds = m_SpineFails = 0;
            ForgetAbility();
            ForgetParty();
            ForgetBootWalk();
            ForgetAdopt();   // r84
            m_Catches.Clear();   // r21: entity indices are reused across loads
            m_Caught = m_CatchNoHost = m_CatchRefused = 0;
        }

        protected override void OnUpdate()
        {
            m_Job.Complete();
            if (m_Armed && m_Disabled)
            {
                DrainWhileDisabled();
                return;
            }
            if (!m_Armed)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_Sections.Start();
            try
            {
                m_Frame++;
                double timeS = ((double)m_Rendering.frameIndex + m_Rendering.frameTime) / 60.0;
                float dt = m_LastTimeS >= 0.0 ? (float)math.clamp(timeS - m_LastTimeS, 0.0, 0.5) : 0f;
                m_LastTimeS = timeS;
                if (!m_StanceDone)
                    SetUpPrefab();
                m_Sections.Lap(SecPrefab);
                RetireCarriers();
                m_Sections.Lap(SecRetire);
                m_SpineWork = false;   // r84: set by BuildOneRun and UpdateGraph (the adoption hold)
                SyncSpines();
                UpdateGraph();
                MaybeLogLiftFeed();   // r62: "Skiers [lifts]" when the graph or the lodges seen changed
                m_Sections.Lap(SecSpines);
                AdvanceRoute();   // r81: a boot walk route build under way takes its next step (SkiCarrierSystem.BootWalk.cs)
                m_Sections.Lap(SecRoutes);
                if (m_AdoptPending)
                    Adopt();
                m_Sections.Lap(SecAdopt);
                if (m_States.Length > 0)
                {
                    HandleEvents();
                    ApplySlideCatches();   // r21: a daytime slide's caught skiers (SkiCarrierSystem.Slide.cs), before the job
                    SampleTraffic();
                    m_Sections.Lap(SecEvents);
                    if (m_States.Length > 0)
                        Schedule(dt);
                    m_Sections.Lap(SecSchedule);
                }
                m_Catches.Clear();   // r21: a catch with no skier on the runs has nobody to catch
                ApplyPractice();   // T332: once per finished skier per day, after HandleEvents released them
                PushTraffic();
                MaybeLogSpread();   // r62: "Skiers [spread]" once a game hour while skiers ride
                if (m_Frame % SummaryEveryFrames == 0 && m_States.Length > 0)
                    Mod.Log.Info($"Skiers: {m_States.Length} on the runs; started {m_Started}, laps {m_Laps}, home {m_Home} ({m_DeadEnd} at a run that " +
                                 $"leads nowhere, {m_RunOutHome} after a run-out), chained {m_Chained}, run-outs to a line {m_RunOutLap}, rehosted {m_Rehosted}, " +
                                 $"top transfers {m_Transfers} ({m_TransferLine} into a line, {m_TransferRefused} refused, {m_TransferReplanned} re-planned, " +
                                 $"{m_TransferReleased} released, {m_TransferLate} skipped for time), " +
                                 $"no run at the top {m_NoRun}, line refused {m_LineFail}, lost {m_Lost}, {BootWalkSummary()}, at frame {m_Simulation.frameIndex}; " +
                                 $"ability: {AbilitySummary()}");
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_DrainOwed = true;           // next frame: every skier on a carrier is released (DrainWhileDisabled)
                m_Riders.TopHandoff = null;   // L1 releases at the top again
                ArmBootWalk(false);           // r18: the hidden walk again
                DropTraffic();                // T3's estimate again
                Mod.Log.Error($"!!! {nameof(SkiCarrierSystem)} EXCEPTION — skiers off until the next load; every skier on a ski carrier is released " +
                              $"next frame:\n{e}");
            }
            m_Sections.Lap(SecLog);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            m_Cost[m_CostNext] = ms;
            m_CostNext = (m_CostNext + 1) % CostSamples;
            if (m_CostCount < CostSamples)
                m_CostCount++;
            m_Sections.End(ms, m_Simulation.frameIndex);
            FlushLoadLine();        // r84: the adoption line, after the timer (PIPELINE: no log line in a timed region)
            FlushRouteWarmLine();   // r81: once per process, after the timer
            FlushPlayWarmLine();    // r84: once per process, after the timer
        }

        private void Schedule(float dt)
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;
            var job = new MoveJob
            {
                States = m_States.AsArray(),
                Pos = m_Pos.AsArray(),
                Tan = m_Tan.AsArray(),
                Half = m_Half.AsArray(),
                Slices = m_Slices.AsArray(),
                Heights = heights,
                Exists = GetEntityStorageInfoLookup(),
                Deleteds = GetComponentLookup<Deleted>(true),
                Vehicles = GetComponentLookup<CurrentVehicle>(true),
                Transforms = GetComponentLookup<Transform>(false),
                Interpolated = GetComponentLookup<InterpolatedTransform>(false),
                Culling = GetComponentLookup<CullingInfo>(false),
                LocalBounds = new Bounds3(new float3(-1f, 0f, -1f), new float3(1f, 2f, 1f)),
                DtS = dt,
                NearEnd = NearEndM,
                TiltRad = math.radians(SkiStance.TiltDeg),
                SlopeShare = SkiStance.SlopeShare,
                BoardYawDeg = SkiStance.BoardYawDeg,
                BoardFlip = SkiStance.BoardFlip,
                SkisCarry = BootWalkRules.CarryOffset(false, m_CarryHand),   // r20: the hand carry is a dev A/B (bridge op skier walk "carry")
                BoardCarry = BootWalkRules.CarryOffset(true),
                SkisCarryRot = BootWalkRules.CarryRotation(false, 0f, m_CarryHand),
                RegularCarryRot = BootWalkRules.CarryRotation(true, SkiCarrierRules.BoardMeshYawRad(SkiCarrierRules.BoardRegular, SkiStance.BoardFlip)),
                GoofyCarryRot = BootWalkRules.CarryRotation(true, SkiCarrierRules.BoardMeshYawRad(SkiCarrierRules.BoardGoofy, SkiStance.BoardFlip)),
            };
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_Job = job.Schedule(m_States.Length, 32, Dependency);
            m_Terrain.AddCPUHeightReader(m_Job);
            Dependency = m_Job;
            if (m_DevSyncTiming)
            {
                m_Job.Complete();
                m_JobMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            }
        }

        // ================================================================ the prefab: stance and gear

        /// <summary>Once per load, when SkiSkierCarrierA is ready: the e-scooter prop ID on its ActivityLocationElement[0] (L1's Standing anchor
        /// riders), the boarders' glide relabel and the gear prefab lookup.</summary>
        private void SetUpPrefab()
        {
            if (m_CarrierPrefab == Entity.Null)
                m_CarrierPrefab = SkiSkierCarrier.Find(m_Prefabs);
            EntityManager em = EntityManager;
            if (!SkiSkierCarrier.Ready(em, m_CarrierPrefab))
                return;
            m_StanceDone = true;
            AnimatedPropID pid = FindScooterProp(out string clip);
            if (pid == AnimatedPropID.None)
                m_StanceLine = "no ElectricScooter clip found: skiers use the plain standing pose";
            else
            {
                DynamicBuffer<ActivityLocationElement> al = em.HasBuffer<ActivityLocationElement>(m_CarrierPrefab)
                    ? em.GetBuffer<ActivityLocationElement>(m_CarrierPrefab)
                    : em.AddBuffer<ActivityLocationElement>(m_CarrierPrefab);
                if (al.Length == 0)
                    al.Add(new ActivityLocationElement { m_PropID = pid, m_Rotation = quaternion.identity });
                else
                {
                    ActivityLocationElement a0 = al[0];
                    a0.m_PropID = pid;
                    al[0] = a0;
                }
                m_StanceLine = $"e-scooter stance (prop {pid.index}, from clip {clip})";
            }
            Mod.Log.Info($"Skiers [stance]: {m_StanceLine}");
            // The boarders' carrier clip (DECISIONS 718 / 734): relabeled once per load (OnGamePreload put the last load's relabel back).
            var relabel = new System.Text.StringBuilder();
            SkiStance.Relabel(em, m_Prefabs, SkiStance.HumanStyles(em, HumanStylesQuery()), SkiStance.GlideClip, relabel);
            Mod.Log.Info($"Skiers [stance]: {SkiStance.Describe()}; boarders {SkiCarrierRules.BoarderShare:P0} of riders ({relabel})");
            ResolveGear();
        }

        /// <summary>The prop ID of the first Body-layer clip whose animation name contains "ElectricScooter", over the human prefabs'
        /// character styles (prop IDs are global: AnimatedSystem.GetPropID by prop name). None when no style has one.</summary>
        private AnimatedPropID FindScooterProp(out string clip)
        {
            clip = null;
            EntityManager em = EntityManager;
            EntityQuery humans = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<HumanData>(), ComponentType.ReadOnly<CharacterElement>());
            var seen = new HashSet<Entity>();
            using (NativeArray<Entity> prefabs = humans.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity h in prefabs)
                {
                    DynamicBuffer<CharacterElement> styles = em.GetBuffer<CharacterElement>(h, true);
                    for (int s = 0; s < styles.Length; s++)
                    {
                        Entity style = styles[s].m_Style;
                        if (!seen.Add(style) || !em.HasBuffer<Game.Prefabs.AnimationClip>(style) ||
                            !m_Prefabs.TryGetPrefab(style, out PrefabBase sp) || !(sp is CharacterStyle cs) || cs.m_Animations == null)
                            continue;
                        DynamicBuffer<Game.Prefabs.AnimationClip> clips = em.GetBuffer<Game.Prefabs.AnimationClip>(style, true);
                        for (int i = 0; i < clips.Length; i++)
                        {
                            Game.Prefabs.AnimationClip c = clips[i];
                            if (!c.m_PropID.isValid || c.m_Layer != AnimationLayer.Body)
                                continue;
                            int info = c.m_InfoIndex >= 0 && c.m_InfoIndex < cs.m_Animations.Length ? c.m_InfoIndex : i;
                            string name = info < cs.m_Animations.Length ? cs.m_Animations[info]?.name : null;
                            if (name != null && name.IndexOf("ElectricScooter", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                clip = name;
                                return c.m_PropID;
                            }
                        }
                    }
                }
            }
            return AnimatedPropID.None;
        }

        private void ResolveGear()
        {
            m_GearResolved = true;
            m_Skis = FindGear(SkisPrefabName);
            m_SkisCarry = FindGear(SkisCarryPrefabName);   // r23: the clamped pair for the carry; a missing one = the worn pair (r22 look)
            m_Board = FindGear(BoardPrefabName);
            m_PolesPrefab = FindGear(PolesPrefabName);
            Mod.Log.Info($"Skiers [gear]: {SkisPrefabName} {(m_Skis.Prefab != Entity.Null ? "found" : "not loaded")}, " +
                         $"{SkisCarryPrefabName} {(m_SkisCarry.Prefab != Entity.Null ? "found" : "not loaded")}, {BoardPrefabName} {(m_Board.Prefab != Entity.Null ? "found" : "not loaded")}, " +
                         $"{PolesPrefabName} {(m_PolesPrefab.Prefab != Entity.Null ? "found" : "not loaded")} — one per rider, never saved; a missing piece is skipped");
        }

        /// <summary>A gear object prefab by name: the name-only PrefabID, else the name scan (a pack prefab is filed under its asset hash,
        /// PIPELINE PREFABID), once per load.</summary>
        private GearPrefab FindGear(string name)
        {
            Entity e = Entity.Null;
            if (m_Prefabs.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), name), out PrefabBase p) && p != null)
                m_Prefabs.TryGetEntity(p, out e);
            if (e == Entity.Null)
            {
                EntityQuery objects = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
                using (NativeArray<Entity> all = objects.ToEntityArray(Allocator.Temp))
                    foreach (Entity candidate in all)
                        if (m_Prefabs.GetPrefabName(candidate) == name)
                        {
                            e = candidate;
                            break;
                        }
            }
            if (e != Entity.Null && EntityManager.HasComponent<ObjectData>(e) && EntityManager.GetComponentData<ObjectData>(e).m_Archetype.Valid)
            {
                EntityArchetype a = EntityManager.GetComponentData<ObjectData>(e).m_Archetype;
                return new GearPrefab { Prefab = e, Archetype = a, Live = LiveGearArchetype(a) };
            }
            return default;
        }

        /// <summary>EntityManager.CreateArchetype(NativeArray&lt;ComponentType&gt;), found by reflection once: a C# call to CreateArchetype with one
        /// argument also weighs its ReadOnlySpan overload, a type the compile references lack (CS0518). Null when not found.</summary>
        internal static MethodInfo NativeArchetypeOverload()   // r88: SkiRiderSystem.TakeWarm.cs too
        {
            foreach (MethodInfo m in typeof(EntityManager).GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.Name != nameof(EntityManager.CreateArchetype))
                    continue;
                try
                {
                    ParameterInfo[] p = m.GetParameters();
                    if (p.Length == 1 && p[0].ParameterType == typeof(NativeArray<ComponentType>))
                        return m;
                }
                catch (Exception)
                {
                    // an overload whose parameter type does not load here
                }
            }
            return null;
        }

        /// <summary>r84 (the r82 noon load: 125 skiers adopted in 28.58 ms, two gear entities each): the archetype CreateGearOf used to reach
        /// in four structural changes (create, Static off, Stopped on, LivePath on), made once per load, so a gear entity is one create. The
        /// component set is SkiCarrierRules.SwapTypes of the prefab's. Default (not Valid) on any failure: CreateGearOf takes the old way.</summary>
        private EntityArchetype LiveGearArchetype(EntityArchetype prefab)
        {
            try
            {
                using (NativeArray<ComponentType> types = prefab.GetComponentTypes(Allocator.Temp))
                {
                    var list = new List<ComponentType>(types.Length + 2);
                    foreach (ComponentType t in types)
                        list.Add(t);
                    List<ComponentType> swapped = SkiCarrierRules.SwapTypes(list, t => t.TypeIndex, ComponentType.ReadWrite<Static>(),
                        new[] { ComponentType.ReadWrite<Stopped>(), ComponentType.ReadWrite<LivePath>() });
                    MethodInfo create = NativeArchetypeOverload();
                    if (create == null)
                        return default;
                    using (var native = new NativeArray<ComponentType>(swapped.ToArray(), Allocator.Temp))
                        return (EntityArchetype)create.Invoke(EntityManager, new object[] { native });
                }
            }
            catch (Exception)
            {
                return default;
            }
        }

        // ================================================================ spines

        /// <summary>Catalog rows -> runs at the catalog's cadence; at most one run's spines built per frame; the native arrays repacked
        /// after any change.</summary>
        private int m_SyncedHazards = int.MinValue;

        private void SyncSpines()
        {
            if (m_Catalog.Rebuilds != m_SyncedRebuilds)
            {
                m_SyncedRebuilds = m_Catalog.Rebuilds;
                if (SkiHazardSystem.Version != m_SyncedHazards)
                {
                    // 1.1 T354b (critique L3): a hazard reason moved (Control -> Danger keeps Open false): the top's timed wait is rebuilt now
                    m_SyncedHazards = SkiHazardSystem.Version;
                    m_TopCache.Clear();
                    OweOpenPass($"hazard version {m_SyncedHazards}");   // r14: no geometry change
                }
                foreach (RunEntry run in m_RunList)
                    run.Seen = false;
                int rows = m_Catalog.RowCount;
                for (int r = 0; r < rows; r++)
                {
                    SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(r);
                    if (!row.Bound || row.OutlineXZ == null || row.OutlineXZ.Length < 3)
                        continue;
                    if (!m_Runs.TryGetValue(row.Entity, out RunEntry run))
                    {
                        run = new RunEntry { Run = row.Entity };
                        m_RunList.Add(run);
                        m_Runs[row.Entity] = run;
                    }
                    run.Seen = true;
                    run.Name = row.Name;
                    run.Features = row.Features;
                    if (run.Band != row.Band || run.Open != row.Open)
                    {
                        OweOpenPass(run.Open != row.Open
                            ? $"\"{row.Name}\" {(row.Open ? "opened" : "closed")}"
                            : $"\"{row.Name}\" band {run.Band} -> {row.Band}");   // r14: a flag, not a geometry change
                        run.Band = row.Band;
                        run.Open = row.Open;
                        m_TopCache.Clear();
                    }
                    if (!ReferenceEquals(run.Outline, row.OutlineXZ))
                    {
                        run.Outline = row.OutlineXZ;
                        run.TopXZ = row.NodeTopPos.xz;
                        run.Owed = true;
                        m_AnyOwed = true;
                    }
                }
                for (int i = m_RunList.Count - 1; i >= 0; i--)
                {
                    if (m_RunList[i].Seen)
                        continue;
                    DropRun(i);
                }
            }
            for (int i = m_RunList.Count - 1; i >= 0; i--)
                if (!Live(m_RunList[i].Run))
                    DropRun(i);
            BuildOneRun();
            if (m_RepackOwed)
                Repack();
        }

        private void DropRun(int i)
        {
            RunEntry run = m_RunList[i];
            m_Runs.Remove(run.Run);
            m_RunList.RemoveAt(i);
            if (run.TrailSource != Entity.Null)
                m_SourceOf[run.Run] = run.TrailSource;   // a deleted trail's old area: where its skiers may go when the area comes back (Undo)
            foreach (Spine sp in run.Spines)
                m_SpineById.Remove(sp.Id);
            run.Spines.Clear();
            RelistSpines($"run \"{run.Name}\" ({run.Run.Index}:{run.Run.Version}) left");
            if (run.Source == SourceTrail)
                m_TrafficGone.Add(run.Run);
        }

        /// <summary>m_Spines = every spine of every run, in run order. The graph geometry is owed (<paramref name="why"/>: the reason line).</summary>
        private void RelistSpines(string why)
        {
            m_Spines.Clear();
            foreach (RunEntry run in m_RunList)
                m_Spines.AddRange(run.Spines);
            m_TopCache.Clear();
            m_TopReach.Clear();
            m_RepackOwed = true;
            OweGeometry(why);
        }

        /// <summary>Builds the spines of one owed run: a trail from its own points, a bowl from its fall lines (TrailSystem.LinesOf), a 1.0.x
        /// run area from its outline's centerline (S1a). Its skiers are re-projected.</summary>
        private void BuildOneRun()
        {
            if (!m_AnyOwed)
                return;
            m_AnyOwed = false;
            foreach (RunEntry run in m_RunList)
            {
                if (!run.Owed)
                    continue;
                run.Owed = false;
                foreach (Spine old in run.Spines)
                    m_SpineById.Remove(old.Id);
                run.Spines.Clear();
                run.Source = SourceArea;
                run.TrailSource = Entity.Null;
                string fail = null;
                if (m_Trails.IsLiveTrail(run.Run))
                {
                    SkiTrail trail = EntityManager.GetComponentData<SkiTrail>(run.Run);
                    run.TrailSource = trail.m_Source;
                    if (trail.m_Kind == TrailRules.TrailBowl)
                    {
                        run.Source = SourceBowl;
                        BowlLines lines = m_Trails.LinesOf(run.Run);
                        if (lines == null || lines.Lines.Count == 0)
                            fail = "no fall line";
                        else
                            for (int k = 0; k < lines.Lines.Count; k++)
                                AddSpine(run, lines.Lines[k].Pos, lines.Lines[k].Width, k, false, null, 0);
                    }
                    else
                    {
                        run.Source = SourceTrail;
                        TrailShape shape = m_Trails.ShapeOf(run.Run);
                        if (shape.Count < 2)
                            fail = "under 2 points";
                        else
                        {
                            float2[] pts = (float2[])shape.Pos.Clone();
                            float[] w = (float[])shape.Width.Clone();
                            bool reversed = HeightAt(pts[0]) < HeightAt(pts[pts.Length - 1]);   // ski downhill, whatever way it was drawn
                            if (reversed)
                            {
                                Array.Reverse(pts);
                                Array.Reverse(w);
                            }
                            AddSpine(run, pts, w, 0, reversed, shape, trail.m_StepCm);
                        }
                    }
                }
                else
                {
                    GroomerPath path = GroomerCenterline.Build(run.Outline, out GroomerPathFail gf);
                    if (path == null || path.Points == null || path.Points.Length < 2)
                        fail = gf.ToString();
                    else
                    {
                        float2[] pts = (float2[])path.Points.Clone();
                        float[] w = SkiCarrierRules.WidthsFromOutline(pts, run.Outline);
                        SkiCarrierRules.OrientDownhill(pts, w, run.TopXZ);
                        AddSpine(run, pts, w, 0, false, null, 0);
                    }
                }
                if (run.Spines.Count == 0)
                {
                    m_SpineFails++;
                    Mod.Log.Info($"Skiers [spine]: run \"{run.Name}\" has no spine ({fail ?? "too short"}); no skiers on it until it changes");
                }
                RelistSpines($"run \"{run.Name}\" ({run.Run.Index}:{run.Run.Version}) has new spines ({run.Spines.Count})");
                Reproject(run);
                m_SpineWork = true;   // r84: the adoption waits a frame (SkiCarrierRules.AdoptHolds)
                foreach (RunEntry other in m_RunList)
                    if (other.Owed)
                    {
                        m_AnyOwed = true;
                        break;
                    }
                return;
            }
        }

        /// <summary>One spine of a run from points in skiing order and their FULL widths. <paramref name="trailShape"/> (a trail): the trail's
        /// own shape, for T3's segments.</summary>
        private void AddSpine(RunEntry run, float2[] pts, float[] fullWidths, int line, bool reversed, TrailShape trailShape, int stepCm)
        {
            var poly = new PolylineSpine(pts, fullWidths);
            if (poly.LengthM < 2f * SkiCarrierRules.PackStepM)
                return;
            var sp = new Spine { Id = m_NextSpineId++, Owner = run, Line = line, Reversed = reversed };
            sp.U = UniformSpine.Of(ref poly);
            sp.Bounds = SpineNearest.Bounds(ref sp.U);   // r84: the nearest-arc reads skip far chunks (Adopt, StartsAtTop, Reproject, Rehost)
            sp.Length = sp.U.LengthM;
            sp.UsableRef = SkiCarrierRules.UsableRef(sp.U.Half);
            if (trailShape != null)
                SetSegments(sp, trailShape, stepCm);
            run.Spines.Add(sp);
            m_SpineById[sp.Id] = sp;
            m_SpineBuilds++;
        }

        /// <summary>Every spine with points into the native arrays; every carrier's slice index follows its spine.</summary>
        private void Repack()
        {
            m_RepackOwed = false;
            m_Pos.Clear();
            m_Tan.Clear();
            m_Half.Clear();
            m_Slices.Clear();
            foreach (Spine sp in m_Spines)
            {
                sp.Slice = -1;
                if (sp.U.Pos == null || sp.U.Pos.Length < 2)
                    continue;
                sp.Slice = m_Slices.Length;
                m_Slices.Add(new SpineSlice { Offset = m_Pos.Length, Count = sp.U.Pos.Length, Step = sp.U.Step });
                for (int k = 0; k < sp.U.Pos.Length; k++)
                {
                    m_Pos.Add(sp.U.Pos[k]);
                    m_Tan.Add(sp.U.Tan[k]);
                    m_Half.Add(sp.U.Half[k]);
                }
            }
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                c.Slice = m_SpineById.TryGetValue(c.SpineId, out Spine sp) ? sp.Slice : -1;
                if (c.Phase == PhaseChain && !m_SpineById.ContainsKey(c.NextSpine))
                {
                    c.Phase = PhaseSki;   // the next run changed under it: decide again at the end
                    c.Decided = 0;
                }
                m_States[i] = c;
            }
        }

        /// <summary>A run's shape moved: its skiers continue from the nearest point of its new spines (their own line, no glide). A skier
        /// left far from them (a trail split, a cut) moves onto the spine it now stands on, if any (Rehost). A run that lost every spine
        /// leaves its skiers still until HandleEvents sends them on.</summary>
        private void Reproject(RunEntry run)
        {
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Run != run.Run)
                    continue;
                Spine best = null;
                float bestS = 0f, bestD = float.MaxValue;
                foreach (Spine sp in run.Spines)
                {
                    float s = SpineNearest.NearestArc(ref sp.U, sp.Bounds, c.LastPos.xz, out float d);
                    if (d < bestD)
                    {
                        bestD = d;
                        bestS = s;
                        best = sp;
                    }
                }
                if (best == null || bestD > HalfAt(best, bestS) + SkiRunGraphRules.JoinMarginM)
                {
                    if (Rehost(ref c, Entity.Null))
                    {
                        m_States[i] = c;
                        continue;
                    }
                    if (best == null)
                    {
                        c.Slice = -1;
                        m_States[i] = c;
                        continue;
                    }
                }
                MoveOnto(ref c, best, bestS, false);
                m_States[i] = c;
                m_Reprojected++;
            }
        }

        /// <summary>Puts a skier state on a spine at arc s, its line fitted to the run, the bottom decided again. A chain (<paramref name="chain"/>)
        /// enters there: the path starts at s with a glide from where the skier is (the lane eases in). A re-projection keeps its lane: the path
        /// starts at the spine's top and the skier continues at s. The carrier's m_Host follows the run (a load adopts it there).</summary>
        private void MoveOnto(ref CarrierState c, Spine sp, float s, bool chain)
        {
            if (c.Run != sp.Run && Live(c.Carrier) && EntityManager.HasComponent<SkiCustodyVehicle>(c.Carrier))
                EntityManager.SetComponentData(c.Carrier, EntityManager.GetComponentData<SkiCustodyVehicle>(c.Carrier).WithHost(sp.Run));
            c.Run = sp.Run;
            c.SpineId = sp.Id;
            c.Slice = sp.Slice;
            if (chain)
            {
                sp.U.Sample(s, out float2 entry, out _, out _);
                c.Path = new SkiPath { SStart = s, SEnd = sp.Length, GlideFrom = c.LastPos.xz, GlideLen = math.max(1f, math.distance(c.LastPos.xz, entry)) };
                c.S = c.Path.Begin;
            }
            else
            {
                c.Path = new SkiPath { SStart = 0f, SEnd = sp.Length, GlideFrom = c.LastPos.xz, GlideLen = 0f };
                c.S = s;
            }
            c.Line = SkiCarrierRules.FitToRun(c.Line, sp.UsableRef);
            c.Phase = PhaseSki;
            c.Decided = 0;
            c.Flags = 0;
            c.GoneFrames = 0;
        }

        /// <summary>The run a skier skied left (deleted, converted, split): the spine it now stands on, preferring the trails made from its
        /// run (a conversion: SkiTrail.m_Source) and its run's old area (Undo), else any open spine within its half width + JoinMarginM with
        /// ChainMinM left below. True when moved (a "rehost": the same carrier, no seat change).</summary>
        private bool Rehost(ref CarrierState c, Entity goneRun)
        {
            Entity run = goneRun != Entity.Null ? goneRun : c.Run;
            m_SourceOf.TryGetValue(run, out Entity oldArea);
            Spine best = null;
            float bestS = 0f, bestScore = float.MaxValue;
            foreach (Spine sp in m_Spines)
            {
                if (sp.Run == run || sp.U.Pos == null || sp.Slice < 0 || !sp.Owner.Open)
                    continue;
                float s = SpineNearest.NearestArc(ref sp.U, sp.Bounds, c.LastPos.xz, out float d);
                if (d > HalfAt(sp, s) + SkiRunGraphRules.JoinMarginM || sp.Length - s < SkiRunGraphRules.ChainMinM)
                    continue;
                bool related = sp.Owner.TrailSource == run || (oldArea != Entity.Null && sp.Run == oldArea);
                float score = related ? d - 1000f : d;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestS = s;
                    best = sp;
                }
            }
            if (best == null)
                return false;
            MoveOnto(ref c, best, bestS, false);
            m_Rehosted++;
            return true;
        }

        private static float HalfAt(Spine sp, float s)
        {
            sp.U.Sample(s, out _, out _, out float half);
            return half;
        }

        private float HeightAt(float2 p)
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            return heights.isCreated ? TerrainUtils.SampleHeight(ref heights, new float3(p.x, 0f, p.y)) : 0f;
        }


        // ================================================================ the top handoff (L1 calls it inside its Proximity pass)

        private bool OnTopHandoff(Entity creature, Entity topStation)
        {
            try
            {
                m_Job.Complete();
                if (!Enabled || !m_Armed || m_Disabled || !SkiSkierCarrier.Ready(EntityManager, m_CarrierPrefab) || !Live(creature) || !Live(topStation))
                    return false;
                NotePlayWarmAtHandoff();   // r84: was the call tree compiled (SkiCarrierSystem.PlayWarm.cs)
                List<Candidate> list = CandidatesAt(topStation);
                if (TryPatrolHandoff(creature, topStation, list, out bool patrolTaken))
                    return patrolTaken;   // 1.1 T319: a patroller sweeps the trail the sweep gives it (SkiCarrierSystem.Patrol.cs)
                NoteRide(creature, topStation);   // r62: the lifts ridden today (SkiCarrierSystem.Spread.cs)
                EntityManager em = EntityManager;
                // S2: the skill is read here, once per carrier, and frozen on it (SkiCarrierSystem.Ability.cs)
                int skill = SkillOf(creature, out uint hash);
                SkiLine baseLine = SkiAbilityRules.LineOf(skill, hash);
                byte ownTier = SkiAbilityRules.TierOf(skill);   // the day ledger counts the skier's own level, not the party's (T342 x T335)
                // T335: a family member picks at the party's skill (the weakest member's) and skis at the party's pace; its own line
                // (lane, turns, skis or board) stays its own (SkiCarrierSystem.Party.cs)
                int party = m_Riders.PartyOf(creature);
                if (party != 0)
                {
                    m_PartyTop++;
                    PartyNumbers(party, creature, skill, hash, out int pickSkill, out float speedCap);
                    if (pickSkill < skill)
                        m_PartySkillLowered++;
                    float own = baseLine.SpeedMps;
                    baseLine.SpeedMps = SkiPartyRules.CapSpeed(own, speedCap);
                    if (baseLine.SpeedMps < own)
                        m_PartySpeedCapped++;
                    skill = pickSkill;
                }
                byte tier = SkiAbilityRules.TierOf(skill);
                GatherTransfers(topStation, creature, baseLine);   // T317: other lifts' lines in reach of this top
                if (list.Count == 0 && m_XferBase.Count == 0)
                {
                    m_NoRun++;
                    return false;
                }
                m_BandScratch.Clear();
                m_ReachScratch.Clear();
                foreach (Candidate k in list)
                {
                    m_BandScratch.Add(k.Spine.Band);
                    m_ReachScratch.Add(k.Spine.Reach);
                }
                bool hasLevel = SkiResortDayRules.HasLevelTrail(m_BandScratch, ownTier);   // T342: the day ledger's "a trail at its level here"
                // S1b: a route back to a lift first; T317: the top transfers are more routes (with none, this is S1b's PickRoute).
                // S2: inside the first class by weight (ceiling x crowd x novelty), seeded per lap: no saved RNG.
                RouteWeights(list, skill, creature);
                TransferWeights(skill);
                TopLiftFactors(creature, list);   // r62: x the lift each route leads to (line, explore, stay; SkiLiftSpreadRules.LiftFactor)
                uint seed = SkiAbilityRules.PickSeed(hash, m_Simulation.frameIndex, SaltTop);
                TopPick pick;
                if (party != 0 && TryPartyPick(party, topStation, list, out pick))
                    m_PartyTopCached++;   // T335: the party's route (the same chair, or the next one)
                else
                {
                    pick = SkiRunGraphRules.PickTop(tier, m_BandScratch, m_ReachScratch, m_XferBand, m_XferHome, m_XferBusy, seed,
                                                    m_RouteWeights, m_XferWeights);
                    if (party != 0 && (pick.Kind == TopPickKind.Run || pick.Kind == TopPickKind.Transfer))
                        NotePartyPick(party, topStation, pick, list);
                }
                if (pick.Kind == TopPickKind.Transfer)
                {
                    m_PicksTransfer++;
                    bool transferred = StartTransfer(creature, topStation, m_XferBase[pick.Index], baseLine, skill);
                    if (transferred)
                        NoteDaySkier(creature, topStation, ownTier, baseLine, hasLevel);
                    return transferred;
                }
                if (pick.Kind != TopPickKind.Run)
                {
                    m_NoRun++;
                    return false;
                }
                Candidate cand = list[pick.Index];
                Spine sp = cand.Spine;
                Transform composed = SkiRiderSystem.Compose(em, creature);
                sp.U.Sample(cand.SEntry, out float2 entry, out float2 tangent, out _);
                var path = new SkiPath
                {
                    SStart = cand.SEntry,
                    SEnd = sp.Length,
                    GlideFrom = composed.m_Position.xz,
                    GlideLen = math.max(1f, math.distance(composed.m_Position.xz, entry)),
                };
                SkiLine line = SkiCarrierRules.FitToRun(baseLine, sp.UsableRef);
                float2 dir = math.normalizesafe(entry - composed.m_Position.xz, tangent);
                var pose = new Transform(composed.m_Position, quaternion.LookRotationSafe(new float3(dir.x, 0f, dir.y), math.up()));
                Entity carrier = CreateCarrier(sp.Run, pose, skill);
                if (!m_Riders.HandOff(creature, carrier, float3.zero, SkiStance.ActivityFor(line.Board)))
                {
                    em.AddComponent<Deleted>(carrier);   // empty: HandOff seated nobody on it
                    return false;
                }
                m_States.Add(new CarrierState
                {
                    Carrier = carrier, Body = creature, Run = sp.Run, Gear = CreateGear(pose, line), Poles = CreatePoles(pose, line),
                    Slice = sp.Slice, SpineId = sp.Id, Skill = skill,
                    S = path.Begin, Path = path, Line = line, LastPos = composed.m_Position, LastUp = math.up(),
                    Prev1 = composed.m_Position.xz, Prev2 = composed.m_Position.xz,
                });
                NoteRun(creature, sp);
                NoteTopPick(topStation, sp);   // r62
                m_Started++;
                NoteDaySkier(creature, topStation, ownTier, baseLine, hasLevel);
                return true;
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_DrainOwed = true;
                m_Riders.TopHandoff = null;
                ArmBootWalk(false);
                DropTraffic();
                Mod.Log.Error($"!!! {nameof(SkiCarrierSystem)} EXCEPTION in the top handoff — skiers off until the next load; every skier on a ski " +
                              $"carrier is released next frame:\n{e}");
                return false;
            }
        }

        /// <summary>The runs a skier can start from this top station: the spine's nearest point within GlideMaxM, at least MinRunM left
        /// below it, its terrain not above the station plus EntryAboveStationM; open runs only (S1b); a bowl's fall line only when that
        /// point lies in its top band (BowlTopBandShare: skiers enter a bowl at the top). Cached per station until a spine, a band or an
        /// open flag changes.</summary>
        private List<Candidate> CandidatesAt(Entity topStation)
        {
            if (m_TopCache.TryGetValue(topStation, out List<Candidate> list))
                return list;
            list = new List<Candidate>();
            m_TopCache[topStation] = list;
            foreach (Candidate k in TopReachAt(topStation))   // r14: a closure refilters, it never re-measures
                if (k.Spine.Owner.Open)
                    list.Add(k);
            return list;
        }

        /// <summary>r14 (perf): every spine that starts a run at this top station, open or not (StartsAtTop), in spine order. Cached until
        /// a spine, a lift or the terrain changes (a graph geometry build, RelistSpines). Empty for a station that is gone.</summary>
        private List<Candidate> TopReachAt(Entity topStation)
        {
            if (m_TopReach.TryGetValue(topStation, out List<Candidate> list))
                return list;
            list = new List<Candidate>();
            m_TopReach[topStation] = list;
            if (!Live(topStation) || !EntityManager.HasComponent<Transform>(topStation))
                return list;
            float3 top = EntityManager.GetComponentData<Transform>(topStation).m_Position;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            foreach (Spine sp in m_Spines)
                if (StartsAtTop(sp, top, ref heights, out float s))
                    list.Add(new Candidate { Spine = sp, SEntry = s });
            return list;
        }

        /// <summary>The one reach test of CandidatesAt and CountAtTop (critique L8: a drift between them would block or free a lift
        /// silently): the spine starts a run from a top station at <paramref name="top"/>, open or not. <paramref name="s"/> = the entry arc.</summary>
        private bool StartsAtTop(Spine sp, float3 top, ref TerrainHeightData heights, out float s)
        {
            s = 0f;
            if (sp.U.Pos == null || sp.Slice < 0)
                return false;
            // r84: a spine whose box lies beyond GlideMaxM is out without a scan (the same false the scan gives: SpineNearest.Beyond)
            if (SpineNearest.Beyond(sp.Bounds, top.xz, SkiCarrierRules.GlideMaxM))
                return false;
            s = SpineNearest.NearestArc(ref sp.U, sp.Bounds, top.xz, out float d);
            if (d > SkiCarrierRules.GlideMaxM || sp.Length - s < SkiCarrierRules.MinRunM)
                return false;
            if (sp.Owner.Source == SourceBowl && s > BowlTopBandShare * sp.Length)
                return false;
            if (heights.isCreated)
            {
                sp.U.Sample(s, out float2 p, out _, out _);
                if (TerrainUtils.SampleHeight(ref heights, new float3(p.x, 0f, p.y)) > top.y + EntryAboveStationM)
                    return false;
            }
            return true;
        }

        /// <summary>1.1 T354a: CandidatesAt's test (StartsAtTop) without the open filter: <paramref name="all"/> runs a skier could start
        /// from this top station whatever their state, <paramref name="open"/> of them open (= CandidatesAt's count). Main thread, at a
        /// graph build only (HazardRules.TopBlocksBoarding).</summary>
        private void CountAtTop(Entity topStation, out int all, out int open, out int timed)
        {
            all = open = timed = 0;
            if (!Live(topStation) || !EntityManager.HasComponent<Transform>(topStation))
                return;
            foreach (Candidate k in TopReachAt(topStation))   // r14: the cached reach, no NearestArc per closure
            {
                // r33: the pure tally (HazardRules.TallyTopRun, LiftBatch LD-H-12). A player-closed trail stays in the reach with Open false.
                // 1.1 T354b (fix-check N1): closed only by a timed morning Control: it opens by itself (read only for a closed run).
                bool runOpen = k.Spine.Owner.Open;
                HazardRules.TallyTopRun(runOpen, !runOpen && TrailRunSource.ClosedOnlyTimed(EntityManager, k.Spine.Owner.Run), ref all, ref open, ref timed);
            }
        }

        /// <summary>1.1 T354b: ski carriers on <paramref name="run"/> now (any phase: skiing, gliding in, chaining on). The slide gate waits
        /// while any is there (T354-DESIGN 2.3: a slide happens only on an empty trail). Main thread; completes the move job.</summary>
        internal int CarriersOn(Entity run)
        {
            m_Job.Complete();
            if (run == Entity.Null)
                return 0;
            int n = 0;
            for (int i = 0; i < m_States.Length; i++)
                if (m_States[i].Run == run)
                    n++;
            return n;
        }

        private uint HashOf(Entity creature)
        {
            EntityManager em = EntityManager;
            Entity citizen = em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen;
            if (citizen != Entity.Null && em.Exists(citizen) && em.HasComponent<Citizen>(citizen))
            {
                Citizen c = em.GetComponentData<Citizen>(citizen);
                return SkiCarrierRules.SkierHash(c.m_PseudoRandom, c.m_BirthDay);
            }
            return math.hash(new int2(creature.Index, creature.Version));
        }

        /// <summary>A ski carrier: SkiSkierCarrierA's archetype minus Static and Owner, plus Stopped, Unspawned, AmusementRideCart and
        /// SkiCustodyVehicle(kind 6, m_Host = the run, S2: m_Aux = the skier's frozen skill + 1). No LivePath: vanilla saves it with its
        /// rider.</summary>
        private Entity CreateCarrier(Entity run, Transform pose, int skill)
        {
            EntityManager em = EntityManager;
            Entity carrier;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                em.CreateEntity(em.GetComponentData<ObjectData>(m_CarrierPrefab).m_Archetype, one);
                carrier = one[0];
            }
            em.RemoveComponent<Static>(carrier);   // SAVED-OK: a carrier holds its rider, vanilla saves both (NEVERSAVED)
            if (em.HasComponent<Owner>(carrier))
                em.RemoveComponent<Owner>(carrier);   // ownerless: no Owner component at all
            em.AddComponent<Stopped>(carrier);
            em.AddComponent<Unspawned>(carrier);
            em.AddComponent<AmusementRideCart>(carrier);
            // SPARE-OK: a new carrier, a new marker
            em.AddComponentData(carrier, new SkiCustodyVehicle(SkiCustodyRules.KindSkiCarrier, run).WithAux(math.clamp(skill, 0, SkiAbilityRules.SkillMax) + 1));
            Set(carrier, new PrefabRef(m_CarrierPrefab));
            Set(carrier, pose);
            Set(carrier, new InterpolatedTransform(pose));
            return carrier;
        }

        /// <summary>The gear seam: the skis (a skier) or the board (a boarder) when that prefab is loaded, else Null.</summary>
        private Entity CreateGear(Transform pose, SkiLine line) =>
            CreateGearOf(line.Board == SkiCarrierRules.BoardNone ? m_Skis : m_Board, pose, line.GearSeed);

        /// <summary>r23: the gear of a WALKER. A skier on foot carries the pair clamped base to base (SkiSkierSkisCarry, one bundle) when that
        /// prefab is loaded, else the worn pair as before. A boarder's board is the same prefab in every phase.</summary>
        private Entity CreateWalkGear(Transform pose, SkiLine line) =>
            line.Board == SkiCarrierRules.BoardNone && m_SkisCarry.Prefab != Entity.Null
                ? CreateGearOf(m_SkisCarry, pose, line.GearSeed)
                : CreateGear(pose, line);

        /// <summary>The poles of a skier when the prefab is loaded; a boarder never carries poles.</summary>
        private Entity CreatePoles(Transform pose, SkiLine line) =>
            line.Board == SkiCarrierRules.BoardNone ? CreateGearOf(m_PolesPrefab, pose, line.PoleSeed) : Entity.Null;

        /// <summary>One never-saved gear entity (LivePath) of a resolved prefab, else Null. <paramref name="seed"/> is its PseudoRandomSeed:
        /// the archetype carries one (ObjectGeometryPrefab.cs:69) that stays 0 when nobody sets it, and MeshColorSystem picks the worn color
        /// from it when the entity's Created / Updated frame runs (SkiCarrierRules.GearColorIndex).</summary>
        private Entity CreateGearOf(GearPrefab kind, Transform pose, ushort seed)
        {
            if (kind.Prefab == Entity.Null)
                return Entity.Null;
            EntityManager em = EntityManager;
            Entity gear;
            bool live = kind.Live.Valid;   // r84: the swapped archetype, one structural change (LiveGearArchetype)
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
            Set(gear, new PrefabRef(kind.Prefab));
            Set(gear, pose);
            Set(gear, new InterpolatedTransform(pose));
            Set(gear, new PseudoRandomSeed(seed));
            return gear;
        }

        // ================================================================ events, the bottom, retire

        /// <summary>The job's flags of the last frame and the run checks: carrier gone, skier lost, run gone or spineless, the bottom.</summary>
        private void HandleEvents()
        {
            bool deleteAll = SkiDeleteAllSystem.RanThisFrame;
            // A carrier Deleted THIS frame (the tag stands until CleanUpSystem) must be handled now, not after the next job: one query
            // emptiness check per frame, the per-carrier Live only in such a frame. Lost riders and gone runs need no same-frame answer:
            // the job's flags (last frame) and SyncSpines (dead runs dropped this frame) say it, with no EntityManager call per skier.
            bool deletedNow = !m_DeletedMarked.IsEmptyIgnoreFilter;
            int held = 0, released = 0, hostLine = 0, hostReleased = 0;
            for (int i = m_States.Length - 1; i >= 0; i--)
            {
                CarrierState c = m_States[i];
                if ((c.Flags & FlagGone) != 0 || (deletedNow && !Live(c.Carrier)))
                {
                    if (OnCarrierGone(ref c, deleteAll))
                    {
                        m_States[i] = c;
                        held++;
                    }
                    else
                    {
                        released++;
                        Remove(i, c);
                    }
                    continue;
                }
                if ((c.Flags & FlagLost) != 0)
                {
                    m_Lost++;   // the game removed the citizen, or someone else took the rider: the carrier is empty
                    Remove(i, c);
                    continue;
                }
                if (c.Phase == PhaseWalk)
                {
                    // r18: no run under a boot walk; its station or lodge is checked every frame (SkiCarrierSystem.BootWalk.cs)
                    if (WalkEvents(ref c, deleteAll))
                        m_States[i] = c;
                    else
                        Remove(i, c);
                    continue;
                }
                if (c.Phase == PhaseTransfer)
                {
                    // T317: no run under a transfer; its target base is checked every frame (one Live per transfer state)
                    if (TransferEvents(ref c, deleteAll))
                        m_States[i] = c;
                    else
                        Remove(i, c);
                    continue;
                }
                bool runStands = m_Runs.TryGetValue(c.Run, out RunEntry run);   // SyncSpines dropped every dead run this frame
                if (!runStands || !m_SpineById.TryGetValue(c.SpineId, out Spine sp))
                {
                    // S1b: the run left (deleted, converted, split) or its spine is being rebuilt. The skier holds still for up to
                    // SuccessorWaitFrames while the successor's spine builds (a conversion's trails, a split's tail), then moves onto the
                    // spine it stands on (Rehost); else, and at once with Delete all, S1a's run-gone rule (the bottom line, else released).
                    bool deleteNow = deleteAll && !runStands;
                    if (!deleteNow)
                    {
                        c.Slice = -1;
                        c.GoneFrames++;
                        // a rehost scans every spine: only with no spine owed, and every RehostEveryFrames while it waits
                        bool tryNow = !m_AnyOwed && (c.GoneFrames % RehostEveryFrames == 1 || c.GoneFrames >= SuccessorWaitFrames);
                        if (tryNow && Rehost(ref c, c.Run))
                        {
                            m_States[i] = c;
                            continue;
                        }
                        if (m_AnyOwed || c.GoneFrames < SuccessorWaitFrames)
                        {
                            m_States[i] = c;
                            continue;
                        }
                    }
                    if (OnRunGone(c, deleteNow))
                        hostLine++;
                    else
                        hostReleased++;
                    Remove(i, c);
                    continue;
                }
                if ((c.Flags & (FlagNearEnd | FlagAtEnd)) != 0 && c.Decided == 0)
                {
                    long d0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    Decide(ref c);
                    m_States[i] = c;
                    SkiWaitProbe.DecideMs += SkiWaitProbe.Ms(d0);
                    SkiWaitProbe.Decides++;
                }
                if ((c.Flags & FlagAtEnd) != 0 && c.Decided != 0)
                {
                    long f0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (Finish(ref c))
                        m_States[i] = c;   // chained onto the next run: still skiing
                    else
                        Remove(i, c);
                    SkiWaitProbe.FinishMs += SkiWaitProbe.Ms(f0);
                    SkiWaitProbe.Finishes++;
                }
            }
            m_Held += held;
            m_ReleasedEvent += released;
            m_HostLine += hostLine;
            m_HostReleased += hostReleased;
            if (held + released > 0)
                Mod.Log.Info($"Skiers [event]: {held + released} ski carriers deleted under their skiers: {held} re-seated on a new carrier, " +
                             $"{released} released{(deleteAll ? " (Delete all)" : "")}, at frame {m_Simulation.frameIndex}");
            if (hostLine + hostReleased > 0)
                Mod.Log.Info($"Skiers [run]: run gone or without a spine — {hostLine} skiers into the bottom lift's line, {hostReleased} released" +
                             $"{(deleteAll ? " (Delete all)" : "")}, at frame {m_Simulation.frameIndex}");
        }

        /// <summary>CarrierDeleted (DecideSki): Hold = a new carrier at the same pose and the skier moved onto it with one Set (the run goes
        /// on); Release = L1's release. True when held (the state now names the new carrier).</summary>
        private bool OnCarrierGone(ref CarrierState c, bool deleteAll)
        {
            m_Gone++;
            EntityManager em = EntityManager;
            bool seated = SeatedOn(c.Body, c.Carrier);   // a carrier already destroyed still names the rider's CurrentVehicle: release it
            if (!seated)
                return false;   // the rider went with it (citizen gone) or was taken: nothing to hold
            // T317: a transfer's carrier is hosted by the target base; r18: a boot walk's by its base (to the line) or its lodge (home)
            Entity host = c.Phase == PhaseTransfer ? c.Base : c.Phase == PhaseWalk ? (c.WalkKind == WalkHome ? c.From : c.Base) : c.Run;
            bool walk = c.Phase == PhaseWalk;
            CustodyOutcome o = SkiCustodyRules.Decide(CustodyState.SkiCarrier, CustodyEvent.CarrierDeleted, Live(host), deleteAll);
            if (o == CustodyOutcome.Hold && SkiSkierCarrier.Ready(em, m_CarrierPrefab))
            {
                Transform pose = em.HasComponent<Transform>(c.Carrier) ? em.GetComponentData<Transform>(c.Carrier) : new Transform(c.LastPos, quaternion.identity);
                Entity carrier = CreateCarrier(host, pose, c.Skill);   // S2: the frozen skill moves with the skier
                HandTo(c.Body, carrier, c.Line.Board, walk);
                if (c.Gear != Entity.Null && Live(c.Gear))
                    em.AddComponent<Deleted>(c.Gear);   // gear carries nobody
                if (c.Poles != Entity.Null && Live(c.Poles))
                    em.AddComponent<Deleted>(c.Poles);
                c.Gear = walk && (c.Flags & FlagWalkHidden) != 0 ? Entity.Null : walk ? CreateWalkGear(pose, c.Line) : CreateGear(pose, c.Line);   // r18: hidden at the door: none
                c.Poles = walk ? Entity.Null : CreatePoles(pose, c.Line);   // r18: a walker carries no poles
                c.Carrier = carrier;
                c.Flags &= unchecked((byte)~FlagGone);
                return true;
            }
            m_Riders.ReleaseFromCarrier(c.Body, c.Carrier, Entity.Null);
            return false;
        }

        /// <summary>HostRemoved / the run's spine failed (DecideSki): Hold = into the line of the bottom lift (when it takes riders), else and
        /// with Delete all the release. True when taken into a line.</summary>
        private bool OnRunGone(CarrierState c, bool deleteAll)
        {
            CustodyOutcome o = SkiCustodyRules.Decide(CustodyState.SkiCarrier, CustodyEvent.HostRemoved, false, deleteAll);
            Entity bottom = c.Base != Entity.Null ? c.Base : NearestBase(c.LastPos.xz);
            if (o == CustodyOutcome.Hold && m_Riders.LapAtBottom(c.Body, bottom) && m_Riders.TakeIntoLine(c.Body, c.Carrier, bottom))
                return true;
            m_Riders.ReleaseFromCarrier(c.Body, c.Carrier, Entity.Null);
            return false;
        }

        private uint LapFramesAt(Entity bottom, float runLengthM, in SkiLine line) =>
            LiftNumbersAt(bottom, out float liftLen, out float speed, out float wait)
                ? SkiCarrierRules.LapFrames(wait, liftLen, speed, runLengthM, line.SpeedMps)
                : uint.MaxValue / 2;

        /// <summary>The lift at this base station: its length (m, base to top), cable speed (m/s) and the wait for its line now (s). False
        /// (and 500 m, 5 m/s, 0 s) when it is no known lift.</summary>
        private bool LiftNumbersAt(Entity bottom, out float liftLen, out float speed, out float waitS)
        {
            RefreshLifts();
            liftLen = 500f;
            speed = 5f;
            waitS = 0f;
            foreach (RideLoop loop in m_Lifts)
            {
                if (loop.Base != bottom)
                    continue;
                liftLen = Live(loop.Top) ? math.distance(EntityManager.GetComponentData<Transform>(loop.Base).m_Position,
                                                         EntityManager.GetComponentData<Transform>(loop.Top).m_Position) : 500f;
                float spacing = 12f;
                int seats = 4;
                if (loop.TypeIndex >= 0 && loop.TypeIndex < SkiCatalog.Lifts.Count)
                {
                    speed = SkiCatalog.Lifts[loop.TypeIndex].SpeedMps;
                    seats = SkiCatalog.Lifts[loop.TypeIndex].SeatsPerCarrier;
                    spacing = SkiCatalog.Lifts[loop.TypeIndex].DesignSpacingM;
                }
                waitS = SkiCarrierRules.LineWaitS(m_Riders.RidersOf(bottom, CustodyState.Line), seats, speed, spacing);
                return true;
            }
            return false;
        }

        /// <summary>The base station of a lift of ours within BottomReachM of the point, nearest first; Null when none.</summary>
        private Entity NearestBase(float2 point)
        {
            RefreshLifts();
            Entity best = Entity.Null;
            float bestD = SkiCarrierRules.BottomReachM * SkiCarrierRules.BottomReachM;
            foreach (RideLoop loop in m_Lifts)
            {
                if (!Live(loop.Base))
                    continue;
                float d = math.distancesq(EntityManager.GetComponentData<Transform>(loop.Base).m_Position.xz, point);
                if (d <= bestD)
                {
                    bestD = d;
                    best = loop.Base;
                }
            }
            return best;
        }

        private void RefreshLifts()
        {
            int rev = m_Riders.LiftsRevision;
            if (rev == m_LiftsRev)
                return;
            m_LiftsRev = rev;
            m_Riders.CopyLifts(m_Lifts);
        }

        /// <summary>Critic 2026-12-04 item 4: skiers switched off for the load must not stay seated on their carriers (EngagedInActivity: no
        /// work, no trips until a reload). Once, on the frame after the exception (the state list is consistent again, the job completed):
        /// every skier goes through L1's ReleaseFromCarrier (the vanilla release, works while L1 is off; a day skier's day ends as at a run's
        /// end), each in its own try so one bad skier cannot stop the rest; every carrier goes to the retire list. Then the heal stops keeping
        /// skiers on our carriers and runs a pass at once (SkiCustodyHeal.NoteCustodyOff): the backstop for a release that threw. One log
        /// line with the counts. Every later frame only retires the emptied carriers (never one with a seated creature). Never throws.</summary>
        private void DrainWhileDisabled()
        {
            if (m_DrainOwed)
            {
                m_DrainOwed = false;
                int released = 0, gone = 0, failed = 0;
                string firstFail = null;
                if (m_Allocated)
                {
                    for (int i = 0; i < m_States.Length; i++)
                    {
                        CarrierState c = m_States[i];
                        try
                        {
                            if (m_Riders.ReleaseFromCarrier(c.Body, c.Carrier, Entity.Null))
                                released++;
                            else
                                gone++;
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            firstFail = firstFail ?? $"{ex.GetType().Name}: {ex.Message}";
                        }
                        m_Retire.Add((c.Carrier, c.Body, c.Gear, c.Poles));
                    }
                    m_States.Clear();
                }
                try
                {
                    World.GetExistingSystemManaged<SkiCustodyHeal>()?.NoteCustodyOff(false, true);
                }
                catch (Exception ex)
                {
                    firstFail = firstFail ?? $"heal: {ex.GetType().Name}: {ex.Message}";
                }
                Mod.Log.Error($"Skiers [disable]: released {released} skier(s) from their ski carriers through the release path, {gone} already off, " +
                              $"{failed} failed (left to SkiCustodyHeal's pass{(firstFail != null ? $"; first: {firstFail}" : "")}); " +
                              $"{m_Retire.Count} carrier(s) to retire, at frame {m_Simulation.frameIndex}");
            }
            if (m_Retire.Count == 0)
                return;
            try
            {
                RetireCarriers();
            }
            catch (Exception)
            {
                m_Retire.Clear();   // a load clears the carriers (ClearSystem)
            }
        }

        /// <summary>Drops a state; its carrier (and gear) retire next frame once nobody sits in it.</summary>
        private void Remove(int i, CarrierState c)
        {
            m_States.RemoveAtSwapBack(i);
            m_Retire.Add((c.Carrier, c.Body, c.Gear, c.Poles));
        }

        /// <summary>Deletes retired carriers whose skier no longer sits in them (never a vehicle with a seated creature).</summary>
        private void RetireCarriers()
        {
            if (m_Retire.Count == 0)
                return;
            EntityManager em = EntityManager;
            for (int i = m_Retire.Count - 1; i >= 0; i--)
            {
                (Entity carrier, Entity body, Entity gear, Entity poles) = m_Retire[i];
                if (Live(carrier) && SeatedOn(body, carrier))
                    continue;   // still occupied (a handback that failed): next frame
                if (Live(carrier))
                {
                    em.AddComponent<Deleted>(carrier);
                    m_Retired++;
                }
                if (gear != Entity.Null && Live(gear))
                    em.AddComponent<Deleted>(gear);
                if (poles != Entity.Null && Live(poles))
                    em.AddComponent<Deleted>(poles);
                m_Retire.RemoveAt(i);
            }
        }

        /// <summary>The handoff primitive (L1 "hand"): one Set of CurrentVehicle + Relative + RidePassengerAnimation (the stance).</summary>
        private void HandTo(Entity body, Entity vehicle, byte board, bool walk = false)
        {
            EntityManager em = EntityManager;
            em.SetComponentData(body, new CurrentVehicle(vehicle, CreatureVehicleFlags.Ready));   // SEAT-OK: a hand from L1's chair or carrier
            em.SetComponentData(body, new Relative { m_Position = float3.zero, m_Rotation = quaternion.identity, m_BoneIndex = new int3(0, -1, -1) });
            if (em.HasComponent<RidePassengerAnimation>(body))
                em.SetComponentData(body, new RidePassengerAnimation
                {
                    m_Activity = (byte)(walk ? ActivityType.Standing : SkiStance.ActivityFor(board)),   // r18: a boot walker stands
                });
        }

        // ================================================================ adoption at load

        /// <summary>Rebuilds the state from the save: every kind-6 carrier with a resident seated in it, its run from m_Host, its arc from the
        /// carrier's Transform. Waits for the spines (AdoptWaitFrames at most). Empty kind-6 carriers are deleted; a skier whose run has no
        /// spine is released.
        /// r84 (the r82 noon load: one frame of 38.40 ms = spines 9.79 + adopt 28.58 for 125 skiers; r80 40.60): the r81 hold pattern and
        /// steps. A frame that built a run's spines or the run graph does not start the adoption (SkiCarrierRules.AdoptHolds, MaxAdoptHolds
        /// frames at most). The first adoption frame takes a snapshot of the save's ski carriers and their seated bodies (BeginAdopt); every
        /// adoption frame then adopts carriers until its step passes AdoptStepMs (AdoptStepGoesOn, one carrier at least), the rest on the next
        /// frames. A carrier not adopted yet keeps its skier seated where the save put it (the heal keeps a kind-6 rider whose m_Host stands,
        /// SkiCustodyHeal.Keeps), as before the first adoption frame; each step checks it again (gone: skipped; nobody seated: deleted).
        /// New skiers handed over meanwhile are in m_States and never in the snapshot. A run edit pauses the steps (m_AnyOwed) as it held the
        /// start. The "Skiers [load]" line names the frames and the steps' ms, written after the frame's timer.</summary>
        private void Adopt()
        {
            m_AdoptFrames++;
            if ((m_Catalog.Rebuilds == 0 || m_AnyOwed || !m_StanceDone) && m_AdoptFrames < AdoptWaitFrames)
                return;
            if (m_AdoptQueue == null)
            {
                if (SkiCarrierRules.AdoptHolds(m_SpineWork, m_AdoptHolds) && m_AdoptFrames < AdoptWaitFrames)
                {
                    m_AdoptHolds++;
                    return;
                }
                if (m_RepackOwed)
                    Repack();
                BeginAdopt();
            }
            AdoptStep();
        }

        /// <summary>r84: the snapshot of the load's adoption: every kind-6 carrier of ours (no placeholder) and the creature seated in each.</summary>
        private void BeginAdopt()
        {
            EntityManager em = EntityManager;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_AdoptBodyOf = new Dictionary<Entity, Entity>();
            using (NativeArray<Entity> seated = m_Seated.ToEntityArray(Allocator.Temp))
            using (NativeArray<CurrentVehicle> rides = m_Seated.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
                for (int i = 0; i < seated.Length; i++)
                    if (rides[i].m_Vehicle != Entity.Null)
                        m_AdoptBodyOf[rides[i].m_Vehicle] = seated[i];
            m_AdoptQueue = new List<Entity>();
            using (NativeArray<Entity> marked = m_Marked.ToEntityArray(Allocator.Temp))
            using (NativeArray<SkiCustodyVehicle> marks = m_Marked.ToComponentDataArray<SkiCustodyVehicle>(Allocator.Temp))
                for (int i = 0; i < marked.Length; i++)
                    if (marks[i].m_Kind == SkiCustodyRules.KindSkiCarrier && !IsPlaceholder(marked[i]))
                        m_AdoptQueue.Add(marked[i]);
            m_AdoptNext = 0;
            m_AdoptStartFrame = m_Simulation.frameIndex;
            m_AdoptSnapMs = SkiWaitProbe.Ms(t0);
            NotePlayWarmAtAdopt();   // r84: was the call tree compiled (SkiCarrierSystem.PlayWarm.cs)
        }

        /// <summary>r84: one adoption step (Adopt's summary). The last step ends the adoption and leaves the "Skiers [load]" line.</summary>
        private void AdoptStep()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int done = 0;
            while (m_AdoptNext < m_AdoptQueue.Count && SkiCarrierRules.AdoptStepGoesOn(SkiWaitProbe.Ms(t0), done))
            {
                AdoptOne(m_AdoptQueue[m_AdoptNext++]);
                done++;
            }
            double ms = SkiWaitProbe.Ms(t0);
            m_AdoptSteps++;
            m_AdoptStepMaxMs = Math.Max(m_AdoptStepMaxMs, ms);
            m_AdoptStepsMs += ms;
            if (m_AdoptNext < m_AdoptQueue.Count)
                return;
            m_AdoptPending = false;
            m_Adopted += m_AdoptCount;
            m_AdoptReleased += m_AdoptReleasedNow;
            m_LoadLine = FormattableString.Invariant(
                $"Skiers [load]: adopted {m_AdoptCount} skiers from the save on {m_Spines.Count} run spines; {m_AdoptReleasedNow} released (run without a ") +
                FormattableString.Invariant(
                $"spine), {m_AdoptEmptied} empty ski carriers deleted; r84 steps: {m_AdoptQueue.Count} carrier(s) in {m_AdoptSteps} step(s) over frames ") +
                FormattableString.Invariant(
                $"{m_AdoptStartFrame}-{m_Simulation.frameIndex}, snapshot {m_AdoptSnapMs:F2} ms, steps {m_AdoptStepsMs:F2} ms in all, at most ") +
                FormattableString.Invariant(
                $"{m_AdoptStepMaxMs:F2} ms in one (step cap {SkiCarrierRules.AdoptStepMs:F1} ms), {m_AdoptHolds} frame(s) held for spine work, ") +
                FormattableString.Invariant($"{m_AdoptGone} gone before their step");
            m_AdoptQueue = null;
            m_AdoptBodyOf = null;
        }

        /// <summary>r84: the adoption of one carrier of the snapshot (the pre-r84 loop body, plus the checks a later frame needs).</summary>
        private void AdoptOne(Entity v)
        {
            EntityManager em = EntityManager;
            if (!Live(v) || !em.HasComponent<SkiCustodyVehicle>(v))
            {
                m_AdoptGone++;   // deleted since the snapshot (Delete all, the heal): not ours to touch
                return;
            }
            SkiCustodyVehicle mark = em.GetComponentData<SkiCustodyVehicle>(v);
            if (!m_AdoptBodyOf.TryGetValue(v, out Entity body) || !SeatedOn(body, v))
            {
                em.AddComponent<Deleted>(v);   // nobody sits in it
                m_AdoptEmptied++;
                return;
            }
            Transform t = em.GetComponentData<Transform>(v);
            if (AdoptWalker(v, mark, body, t))
            {
                m_AdoptCount++;   // r18: a boot walker (Standing, m_Host no run): resumed to its line or released at its lodge
                return;
            }
            Spine sp = null;
            float s = 0f, bestD = float.MaxValue;
            if (m_Runs.TryGetValue(mark.m_Host, out RunEntry hostRun))
                foreach (Spine cand in hostRun.Spines)
                {
                    if (cand.U.Pos == null || cand.Slice < 0)
                        continue;
                    float cs = SpineNearest.NearestArc(ref cand.U, cand.Bounds, t.m_Position.xz, out float cd);   // r84: far chunks skipped
                    if (cd < bestD)
                    {
                        bestD = cd;
                        s = cs;
                        sp = cand;
                    }
                }
            if (sp == null && AdoptTransfer(v, mark, body, mark.m_Host, t))
            {
                m_Riders.NoteAdoptedSkier(body);   // its day back in the books (critic item 3)
                m_AdoptCount++;
                return;
            }
            if (sp == null)
            {
                if (m_Riders.ReleaseFromCarrier(body, v, Entity.Null))
                    m_Retire.Add((v, body, Entity.Null, Entity.Null));
                m_AdoptReleasedNow++;
                return;
            }
            int skill = AdoptSkill(v, mark, body, out uint hash);   // S2: the skill frozen at the handoff, not today's
            SkiLine line = SkiCarrierRules.FitToRun(SkiAbilityRules.LineOf(skill, hash), sp.UsableRef);
            if (em.HasComponent<RidePassengerAnimation>(body))
                em.SetComponentData(body, new RidePassengerAnimation { m_Activity = (byte)SkiStance.ActivityFor(line.Board) });
            m_States.Add(new CarrierState
            {
                Carrier = v, Body = body, Run = sp.Run, Gear = CreateGear(t, line), Poles = CreatePoles(t, line), Slice = sp.Slice, SpineId = sp.Id, S = s,
                Skill = skill,
                Path = new SkiPath { SStart = 0f, SEnd = sp.Length, GlideFrom = t.m_Position.xz },
                Line = line, LastPos = t.m_Position, LastUp = math.up(), Prev1 = t.m_Position.xz, Prev2 = t.m_Position.xz,
            });
            m_Riders.NoteAdoptedSkier(body);   // its day back in the books (critic item 3)
            m_AdoptCount++;
        }

        // r84: the adoption in steps (Adopt). Reset per load (ForgetAdopt).
        private List<Entity> m_AdoptQueue;
        private Dictionary<Entity, Entity> m_AdoptBodyOf;
        private int m_AdoptNext, m_AdoptHolds, m_AdoptSteps, m_AdoptCount, m_AdoptEmptied, m_AdoptReleasedNow, m_AdoptGone;
        private uint m_AdoptStartFrame;
        private double m_AdoptSnapMs, m_AdoptStepsMs, m_AdoptStepMaxMs;
        private bool m_SpineWork;      // this frame built a run's spines or ran the run graph (BuildOneRun, UpdateGraph)
        private string m_LoadLine;     // the "Skiers [load]" line, written after the frame's timer (FlushLoadLine)

        private void ForgetAdopt()
        {
            m_AdoptQueue = null;
            m_AdoptBodyOf = null;
            m_AdoptNext = m_AdoptHolds = m_AdoptSteps = m_AdoptCount = m_AdoptEmptied = m_AdoptReleasedNow = m_AdoptGone = 0;
            m_AdoptStartFrame = 0;
            m_AdoptSnapMs = m_AdoptStepsMs = m_AdoptStepMaxMs = 0.0;
            m_SpineWork = false;
            m_LoadLine = null;
        }

        private void FlushLoadLine()
        {
            if (m_LoadLine == null)
                return;
            Mod.Log.Info(m_LoadLine);
            m_LoadLine = null;
        }

        /// <summary>T317: a saved skier mid-transfer (its carrier's m_Host is a lift's base station, not a run) resumes the glide from the
        /// carrier's pose to that base's line gate. False when the host is no live base of a known lift (the caller releases it).</summary>
        private bool AdoptTransfer(Entity carrier, SkiCustodyVehicle mark, Entity body, Entity host, Transform at)
        {
            if (!Live(host))
                return false;
            RefreshLifts();
            bool known = false;
            foreach (RideLoop loop in m_Lifts)
                known |= loop.Base == host;
            if (!known)
                return false;
            int skill = AdoptSkill(carrier, mark, body, out uint hash);
            SkiLine line = SkiAbilityRules.LineOf(skill, hash);
            float2 from = at.m_Position.xz, gate = m_Riders.LineGateOf(host).xz;
            float len = math.max(1f, math.distance(from, gate));
            EntityManager em = EntityManager;
            if (em.HasComponent<RidePassengerAnimation>(body))
                em.SetComponentData(body, new RidePassengerAnimation { m_Activity = (byte)SkiStance.ActivityFor(line.Board) });
            m_States.Add(new CarrierState
            {
                Carrier = carrier, Body = body, Run = Entity.Null, Base = host, From = Entity.Null,
                Gear = CreateGear(at, line), Poles = CreatePoles(at, line), Slice = -1, SpineId = 0, Skill = skill,
                Phase = PhaseTransfer, Decided = 1, S = 0f, CruiseMps = SkiCarrierRules.TransferCruiseMps(line.SpeedMps, HeightAt(from) - HeightAt(gate), len),
                Path = new SkiPath { GlideFrom = from, OutTo = gate, OutLen = len },
                Line = line, LastPos = at.m_Position, LastUp = math.up(), Prev1 = from, Prev2 = from,
            });
            m_TransferAdopted++;
            return true;
        }

        // ================================================================ T3 hook, compose, dev

        /// <summary>The T3 hook: skiers per SkiCarrierRules.SegmentM segment of this run's spine, from the top (into is cleared). Returns the
        /// total; 0 and an empty list when the run has no spine. Main thread.</summary>
        public int SkierCounts(Entity run, List<int> into)
        {
            m_Job.Complete();
            into.Clear();
            if (!m_Runs.TryGetValue(run, out RunEntry entry) || entry.Spines.Count == 0 || entry.Spines[0].U.Pos == null)
                return 0;
            Spine sp = entry.Spines[0];   // a bowl: its first fall line's length; the other lines map by their share of their own length
            int n = SkiCarrierRules.SegmentCount(sp.Length);
            for (int k = 0; k < n; k++)
                into.Add(0);
            int total = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Run != run || c.S < c.Path.SStart || c.S > c.Path.SEnd)
                    continue;
                float own = m_SpineById.TryGetValue(c.SpineId, out Spine on) && on.Length > 0f ? on.Length : sp.Length;
                into[SkiCarrierRules.SegmentOf(c.S / own * sp.Length, sp.Length)]++;
                total++;
            }
            return total;
        }

        /// <summary>Every skier with its carrier, for SkiRiderComposeSystem's drawn-pose pass.</summary>
        internal void CopySeated(NativeList<Entity> bodies, NativeList<Entity> vehicles)
        {
            m_Job.Complete();
            for (int i = 0; i < m_States.Length; i++)
            {
                bodies.Add(m_States[i].Body);
                vehicles.Add(m_States[i].Carrier);
            }
        }

        /// <summary>Dev (bridge op skier "endless"): every skier whose bottom lift takes riders goes another lap, time budget ignored.</summary>
        public void DevEndless(bool on)
        {
            m_DevEndless = on;
            Mod.Log.Info($"Skiers [dev]: endless laps {(on ? "on" : "off")}");
        }

        /// <summary>Dev (bridge op skier "timing"): completes the job right after scheduling to time it (DevRead "jobMs"). Off in play.</summary>
        public void DevSyncTiming(bool on) => m_DevSyncTiming = on;

        public string DevRead()
        {
            m_Job.Complete();
            int ski = 0, lead = 0, home = 0, glide = 0, chain = 0, homeOut = 0, waiting = 0, transfer = 0, walking = 0;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.GoneFrames > 0) waiting++;
                if (c.Phase == PhaseWalk) walking++;
                else if (c.Phase == PhaseLeadOut) lead++;
                else if (c.Phase == PhaseHome) home++;
                else if (c.Phase == PhaseChain) chain++;
                else if (c.Phase == PhaseHomeOut) homeOut++;
                else if (c.Phase == PhaseTransfer) transfer++;
                else if (c.S < c.Path.SStart) glide++;
                else ski++;
            }
            CostPercentiles(out double p50, out double p95, out double max);
            var sb = new StringBuilder();
            sb.Append("{\"skiers\":").Append(m_States.Length).Append(",\"skiing\":").Append(ski).Append(",\"gliding\":").Append(glide)
              .Append(",\"leadOut\":").Append(lead).Append(",\"goingHome\":").Append(home).Append(",\"chaining\":").Append(chain)
              .Append(",\"runOutHome\":").Append(homeOut).Append(",\"transferring\":").Append(transfer).Append(",\"walking\":").Append(walking)
              .Append(BootWalkCounters()).Append(",\"waiting\":").Append(waiting).Append(",\"spines\":").Append(m_Slices.Length)
              .Append(",\"runs\":").Append(m_RunList.Count).Append(",\"spineBuilds\":").Append(m_SpineBuilds).Append(",\"spineFails\":").Append(m_SpineFails)
              .Append(",\"started\":").Append(m_Started).Append(",\"noRun\":").Append(m_NoRun).Append(",\"laps\":").Append(m_Laps)
              .Append(",\"home\":").Append(m_Home).Append(",\"lineFail\":").Append(m_LineFail).Append(",\"lost\":").Append(m_Lost)
              .Append(",\"gone\":").Append(m_Gone).Append(",\"held\":").Append(m_Held).Append(",\"releasedEvent\":").Append(m_ReleasedEvent)
              .Append(",\"hostLine\":").Append(m_HostLine).Append(",\"hostReleased\":").Append(m_HostReleased).Append(",\"reprojected\":").Append(m_Reprojected)
              .Append(",\"adopted\":").Append(m_Adopted).Append(",\"adoptReleased\":").Append(m_AdoptReleased).Append(",\"retired\":").Append(m_Retired)
              .Append(",\"retirePending\":").Append(m_Retire.Count)
              .Append(",\"deadEnd\":").Append(m_DeadEnd).Append(",\"runOutHomeDone\":").Append(m_RunOutHome).Append(",\"chained\":").Append(m_Chained)
              .Append(",\"runOutLap\":").Append(m_RunOutLap).Append(",\"rehosted\":").Append(m_Rehosted)
              .Append(",\"transfers\":").Append(m_Transfers).Append(",\"transferLine\":").Append(m_TransferLine).Append(",\"transferRefused\":").Append(m_TransferRefused)
              .Append(",\"transferReleased\":").Append(m_TransferReleased).Append(",\"transferReplanned\":").Append(m_TransferReplanned)
              .Append(",\"transferLate\":").Append(m_TransferLate).Append(",\"transferAdopted\":").Append(m_TransferAdopted).Append(",\"endless\":").Append(m_DevEndless ? "true" : "false")
              .Append(",\"disabled\":").Append(m_Disabled ? "true" : "false").Append(",\"gear\":").Append(m_Skis.Prefab != Entity.Null ? "true" : "false")
              .Append(",\"board\":").Append(m_Board.Prefab != Entity.Null ? "true" : "false")
              .Append(",\"poles\":").Append(m_PolesPrefab.Prefab != Entity.Null ? "true" : "false")
              .Append(",\"stance\":\"").Append(m_StanceLine.Replace("\"", "'")).Append('"')
              .Append(AbilityJson())
              .Append(PartyJson())
              .Append(FormattableString.Invariant($",\"costP50\":{p50:F4},\"costP95\":{p95:F4},\"costMax\":{max:F4},\"costSamples\":{m_CostCount},\"jobMs\":{m_JobMs:F4},")).Append(m_Sections.Json()).Append('}');   // not "F4}}}": inside a format item "}}" joins the format string (invalid JSON)
            return sb.ToString();
        }

        /// <summary>Dev (bridge op skier "check"): skiers on the spine part of their run that stand outside the run's outline, and skiers in a
        /// clear turn that lean out of it (from the last three written positions and the written body up).</summary>
        public string DevCheck()
        {
            m_Job.Complete();
            int onRun = 0, outside = 0, turning = 0, leanWrong = 0;
            float maxLean = 0f;
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                if (c.Phase != PhaseSki || c.S < c.Path.SStart || c.S > c.Path.SEnd || !m_SpineById.TryGetValue(c.SpineId, out Spine sp))
                    continue;
                onRun++;
                if (sp.Outline != null && !SkiCarrierRules.InsidePolygon(c.LastPos.xz, sp.Outline))
                    outside++;
                float2 d1 = c.Prev1 - c.Prev2, d2 = c.LastPos.xz - c.Prev1;
                float l1 = math.length(d1), l2 = math.length(d2);
                float lean = math.degrees(math.acos(math.saturate(c.LastUp.y)));
                maxLean = math.max(maxLean, lean);
                if (l1 < 1e-3f || l2 < 1e-3f)
                    continue;
                float turn = (d1.x * d2.y - d1.y * d2.x) / (l1 * l2);   // < 0: a right turn (right = (t.y, -t.x))
                if (math.abs(turn) < 0.002f || lean < 1f)
                    continue;
                turning++;
                float2 h = d2 / l2;
                float leanRight = math.dot(c.LastUp.xz, new float2(h.y, -h.x));
                if ((turn < 0f) != (leanRight > 0f))
                    leanWrong++;
            }
            return FormattableString.Invariant(
                $"{{\"onRun\":{onRun},\"outside\":{outside},\"turning\":{turning},\"leanWrong\":{leanWrong},\"maxLeanDeg\":{maxLean:F2},\"frame\":{m_Simulation.frameIndex}}}");
        }

        // ================================================================ helpers

        private bool SeatedOn(Entity body, Entity carrier)
        {
            EntityManager em = EntityManager;
            return body != Entity.Null && em.Exists(body) && !em.HasComponent<Deleted>(body) && em.HasComponent<CurrentVehicle>(body) &&
                   em.GetComponentData<CurrentVehicle>(body).m_Vehicle == carrier;
        }

        private Entity CitizenOf(Entity body)
        {
            EntityManager em = EntityManager;
            if (!Live(body) || !em.HasComponent<Game.Creatures.Resident>(body))
                return Entity.Null;
            Entity c = em.GetComponentData<Game.Creatures.Resident>(body).m_Citizen;
            return c != Entity.Null && em.Exists(c) ? c : Entity.Null;
        }

        private bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e);

        private bool IsPlaceholder(Entity v)
        {
            EntityManager em = EntityManager;
            if (!em.HasComponent<PrefabRef>(v))
                return true;
            Entity p = em.GetComponentData<PrefabRef>(v).m_Prefab;
            return !em.HasComponent<PrefabData>(p) || !em.IsComponentEnabled<PrefabData>(p);
        }

        private void Set<T>(Entity e, T value) where T : unmanaged, IComponentData
        {
            if (EntityManager.HasComponent<T>(e))
                EntityManager.SetComponentData(e, value);
            else
                EntityManager.AddComponentData(e, value);
        }

        private void CostPercentiles(out double p50, out double p95, out double max)
        {
            if (m_CostCount == 0)
            {
                p50 = p95 = max = 0;
                return;
            }
            var s = new double[m_CostCount];
            Array.Copy(m_Cost, s, m_CostCount);
            Array.Sort(s);
            p50 = s[m_CostCount / 2];
            p95 = s[math.min(m_CostCount - 1, (int)(m_CostCount * 0.95))];
            max = s[m_CostCount - 1];
        }
    }
}
