// SkiCarrierSystem: real citizens ski down. A skier rides an invisible ski carrier (SkiSkierCarrierA, kind 6) that a Burst job moves
// along a spine (ISpineSource: arc length -> plan position, tangent, half width). The pure rules (lines across the width, S-turns, the
// lean, the time budget, the packed spine) are SkiCarrierRules.cs, host-tested (tests/LiftBatch SC-1..SC-11, SC-P).
// Custody rules (never broken here): the seat is the rider system's vanilla boarding; a carrier is never deleted
// while a creature sits in it; every exit goes through the rider system (EngagedInActivity removed); Exists and not Deleted before every
// touch; every carrier carries SkiCustodyVehicle with m_Host set; positions of off-screen riders are composed (parent Transform x
// Relative), never their own Transform. The decision matrix is SkiCustodyRules.DecideSki.
// Phase: Modification4B, AFTER SkiRiderSystem (its TopHandoff runs inside it) and BEFORE SkiCustodyHeal (Mod.cs). Main thread: events,
// handoffs, structural changes (rare). Per frame: one IJobParallelFor over the carriers on Dependency, terrain heights as a CPU reader.
// LOG DISCIPLINE: "Skiers" lines: created, the stance and gear lines once per load, ARMED + adoption per load, one line per removal
// event, a summary of handoffs every 4096 frames while skiers ski, the graph line when its counts change, an EXCEPTION line per
// fault (.Faults.cs).
// Engine notes: EngineNotes/SkiCarrierSystem.md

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
        /// <summary>The gear object prefabs (A1). The meshes are lettered (SkiSkierSkisA Mesh); these names are not.</summary>
        internal const string SkisPrefabName = "SkiSkierSkis", SkisCarryPrefabName = "SkiSkierSkisCarry", BoardPrefabName = "SkiSkierBoard", PolesPrefabName = "SkiSkierPoles";

        private const float NearEndM = 45f;           // decide the bottom this far before the run's end (the slow-down ramp is RampM)
        private const int AdoptWaitFrames = 1800;     // the catalog's first rebuild and the spines of a load: thirty seconds at most
        private const int CostSamples = 600;
        private const int SummaryEveryFrames = 4096;

        private const byte FlagNearEnd = 1, FlagAtEnd = 2, FlagLost = 4, FlagGone = 8;
        // FlagFork: the job's signal that the skier reached ForkFlagS (decide the fork at ForkAt); FlagForkTurn: the path ends at a fork
        // and PhaseChain takes the branch (the job never sets or reads it). SkiCarrierSystem.Graph.cs.
        private const byte FlagFork = 64, FlagForkTurn = 128;
        // PhaseChain = at the end, onto the next run (NextSpine at NextEntry); PhaseHomeOut = a run-out to a base, released there.
        // PhaseTransfer = a top transfer: a straight glide from the unload point to another lift's line gate (Path.GlideFrom ->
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
            public int SpineId;          // the spine (Spine.Id) it skis; a bowl has one per fall line
            public int NextSpine;        // PhaseChain's next spine and its entry arc
            public float NextEntry;
            public byte Hops;            // runs chained since the lift (SkiRunGraphRules.MaxHops)
            public float ForkAt;         // the next fork on this spine (its leave arc), decided at ForkFlagS; 0 = none. Never saved
            public float ForkFlagS;
            public int GoneFrames;       // frames since its run left (waiting for a successor: a split, a conversion)
            public Entity From;          // a transfer's top station (Null after a load)
            public float CruiseMps;      // a transfer's cruise speed (SkiCarrierRules.TransferCruiseMps)
            public int Skill;            // the skier's skill frozen at the handoff (SkiAbilityRules points; also the carrier's m_Aux - 1)
            public float S;
            public SkiPath Path;
            public SkiLine Line;
            public byte Flags, Phase, Decided;
            public float3 LastPos, LastUp;
            public float2 Prev1, Prev2;  // the two positions written before LastPos (dev lean check)
            // PhaseWalk (SkiCarrierSystem.BootWalk.cs): the walk path (S = meters walked), to the line, home or to lunch (BootWalkGoal), the frame a home walker is
            // released at its lodge (From) and the carry height scale (a child's shoulder)
            public WalkPath Walk;
            public byte WalkKind;
            public uint HomeAt;
            public float CarryScale;
            public float Pace;           // m/s: WalkMps, slower when the path came out shorter than planned (BootWalkRules.PaceFor)
            public float RibbonLift;     // m over the terrain: the drawn trail ribbon under the skis (SkierRibbonRules, rate-limited); 0 off it
            public float StepOffM;       // m over the terrain: the unload deck it started on (StationDeckRules.StepOffLift over its glide); 0 = none
            public float EaseM, EaseSlope, EaseS;   // the rest of the line it had before its run's things changed (SkierClear.Shift), from arc EaseS on
            public byte Hidden;          // 1 = skied hidden (a glide or transfer that does not read, SkiCarrierRules.GlideVisible)
            public WorldPickRules.PickTrail Trail;   // its last places, for a click (SkiCarrierSystem.Pick.cs)
            public SkierRest Rest;       // its stop on this run (SkiCarrierSystem.Rest.cs)
            public SkierLook Look;       // what its body shows (SkiPoseRules), for SkiRiderComposeSystem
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
            [ReadOnly] public NativeArray<ClearSlice> ClearSlices;    // per slice: the things on the run (SkiCarrierSystem.Clear.cs)
            [ReadOnly] public NativeArray<ClearSection> ClearSections;
            [ReadOnly] public NativeArray<ClearGap> ClearGaps;
            [ReadOnly] public NativeArray<float> RibbonDepth;         // per spine sample: the trail's snow depth, m (SkiCarrierSystem.Ribbon.cs)
            [ReadOnly] public NativeArray<RibbonSlice> RibbonSlices;  // per slice
            public float RibbonStep;                                  // SkierRibbonRules.MaxRateMps x DtS
            [ReadOnly] public NativeArray<StationGround> KeepStations;   // the stations' solid ground: the ribbon's holes
            [ReadOnly] public TerrainHeightData Heights;
            [ReadOnly] public EntityStorageInfoLookup Exists;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public ComponentLookup<CurrentVehicle> Vehicles;
            [NativeDisableParallelForRestriction] public ComponentLookup<Transform> Transforms;
            [NativeDisableParallelForRestriction] public ComponentLookup<InterpolatedTransform> Interpolated;
            [NativeDisableParallelForRestriction] public ComponentLookup<CullingInfo> Culling;
            public Bounds3 LocalBounds;
            public float DtS;
            public float RealS;        // PickClock
            public float HiddenRate;   // a hidden glide or transfer moves on the game clock (SkiPaceRules.HiddenRate)
            public float NearEnd;
            public float TiltRad, SlopeShare, BoardYawDeg;
            public bool BoardFlip;
            public bool Posture;       // the body works (SkiStance.Working); false = one held frame
            public float ClockS;       // movement seconds this load
            // the boot walk's carry (body frame): skis, a regular board, a goofy board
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
                float ribbon = 0f;
                float dts = c.Hidden != 0 ? DtS * HiddenRate : DtS;   // nobody sees it: the game clock (SkiPaceRules)
                if (c.Phase == PhaseTransfer)
                {
                    // a straight glide or skate from the unload point to the other lift's line gate, no spine
                    SkiPose at = SkiCarrierRules.TransferPose(c.Path, c.S, c.CruiseMps);
                    float st = SkiCarrierRules.Advance(c.S, dts, at);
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
                    ClearNear near = Near(c, c.S);
                    SkiPose here = SkiCarrierRules.Pose(ref spine, c.Line, c.Path, c.S, near);
                    // the unload stagger (s before the glide's begin) keeps the shown rate, so a cabin's skiers still leave one after another
                    float s = SkiCarrierRules.Advance(c.S, c.S >= c.Path.Begin ? dts : DtS, here);
                    if (c.Hidden != 0)
                        s = SkiPaceRules.HiddenGlideS(c.S, s, c.Path.SStart);   // shown again at the spine entry, never past it
                    if (c.Rest.At.Any)
                        s = Hold(ref c, s);
                    if (s >= c.Path.Finish)
                    {
                        s = c.Path.Finish;
                        c.Flags |= FlagAtEnd;
                    }
                    if (c.Decided == 0 && s >= c.Path.SEnd - NearEnd)
                        c.Flags |= FlagNearEnd;
                    if (c.ForkAt > 0f && c.Decided == 0 && s >= c.ForkFlagS)
                        c.Flags |= FlagFork;
                    if (s - c.S > SkierClear.StepM)
                        near = Near(c, s);   // a long frame
                    p = SkiCarrierRules.Pose(ref spine, c.Line, c.Path, s, near);
                    c.S = s;
                    ribbon = RibbonTarget(ref spine, slice, c, s, p.Position, near);
                }
                // the skis stand on the drawn ribbon, not the terrain under it; a transfer glides off it. GearClearM over that surface:
                // the terrain mesh and the ribbon's chords bulge between their samples
                c.RibbonLift = SkierRibbonRules.Approach(c.RibbonLift, ribbon, RibbonStep);
                float3 pos = new float3(p.Position.x, 0f, p.Position.y);
                float lift = c.RibbonLift;
                if (c.StepOffM > 0f)
                    lift = math.max(lift, StationDeckRules.StepOffLift(c.StepOffM, math.distance(c.Path.GlideFrom, p.Position)));
                pos.y = TerrainUtils.SampleHeight(ref Heights, pos) + lift + RiderGearRules.GearClearM;
                float2 heading = p.Heading;
                float across = 0f, down = 0f, stoodS = 0f;   // across 1 = it stands at the side of the trail, the skis across the slope; down 1 = it fell
                bool rests = c.Rest.At.Any && math.abs(c.S - c.Rest.At.S) < SkiStopRules.FallInM, fall = rests && c.Rest.Kind == RestFall;
                if (rests)
                {
                    float own = SkiPoseRules.Own(c.Body.Index, c.Body.Version);
                    across = SkiStopRules.Across(c.Rest.At, c.S);
                    stoodS = c.Rest.Arrived > 0f ? ClockS - c.Rest.Arrived : 0f;
                    if (fall)
                        down = SkiStopRules.Down(c.Rest.At, c.S, stoodS, own);
                    heading = SkiStopRules.Turned(heading, across * (fall ? SkiStopRules.FallYawRad(own) : SkiStopRules.YawRad(c.Rest.At, own)));
                }
                float3 fwd = new float3(heading.x, 0f, heading.y);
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
                float roll = SkiCarrierRules.StackRoll(p.LeanRad, crossRad) * (1f - across);   // who stands stands upright, on the uphill edges
                roll = math.lerp(roll, crossRad + SkiStopRules.FallRollRad, down);
                float edge = math.lerp(roll - crossRad, SkiStopRules.FallEdgeRad, down);   // the gear against the snow
                byte board = c.Line.Board;
                pos += normal * SkiCarrierRules.BoardLift(edge);   // skis or board off the snow along its normal; the rider moves with them
                float slopeDown = SkiCarrierRules.SlopeDown(behind, ahead);
                float tilt = board == SkiCarrierRules.BoardNone ? TiltRad : math.radians(SkiCarrierRules.BoardTiltDeg);
                // the hands' middle: the poles' grips stay in the hands of the frame the body shows (SkiPoseRules.Hand)
                float3 hand;
                float lie = 0f;   // 1 = the poles lie in the snow
                if (Posture)
                {
                    float own = SkiPoseRules.Own(c.Body.Index, c.Body.Version);
                    bool works = SkiPoseRules.Posture;   // off: the still frame, but a stop still has its own body
                    float frame = works ? SkiPoseRules.Frame(p.SpeedMps, SkiPoseRules.Turn(c.Line, c.Path, c.S), c.Line.Tier, own)
                                        : SkiPoseRules.StillFrame(RiderGearRules.StanceVariant(c.Body.Index, c.Body.Version));
                    c.Look = new SkierLook { T = board == SkiCarrierRules.BoardNone ? frame / SkiPoseRules.Fps : works ? SkiPoseRules.BoardTime(ClockS, own) : 0f };
                    if (works)
                        tilt = SkiPoseRules.TiltRad(p.SpeedMps, tilt);
                    if (fall)
                        c.Look = SkiPoseRules.Fall(c.Rest.At, c.S, frame, stoodS, LeaveS(c) - ClockS, own, out hand, out lie);
                    else if (rests && board == SkiCarrierRules.BoardNone)
                    {
                        float leave = LeaveS(c);
                        bool cheers = c.Rest.Cheers && c.Rest.Arrived > 0f && leave - c.Rest.Arrived >= SkiStopRules.CheerStandS;
                        c.Look = SkiPoseRules.Stand(c.Rest.At, c.S, frame, stoodS, leave - ClockS, own, cheers, out hand);
                    }
                    else
                        hand = SkiPoseRules.Hand(frame);
                }
                else
                    hand = RiderGearRules.StanceHand(RiderGearRules.StanceVariant(c.Body.Index, c.Body.Version));
                tilt *= 1f - across;
                float slopeShare = SlopeShare * (1f - across);
                quaternion rot = SkiCarrierRules.BodyRotation(fwd, SkiCarrierRules.RollUp(fwd, roll), slopeDown, slopeShare, tilt,
                    SkiCarrierRules.BoardYawRad(board, BoardYawDeg));
                Write(c.Carrier, pos, rot);
                if (c.Gear != Entity.Null && Exists.Exists(c.Gear) && !Deleteds.HasComponent(c.Gear))
                {
                    SkiCarrierRules.GearAxes(behind, ahead, normal, edge, out float3 skiFwd, out float3 skiUp);
                    quaternion gearRot = quaternion.LookRotationSafe(skiFwd, skiUp);
                    if (board != SkiCarrierRules.BoardNone)
                        gearRot = math.mul(gearRot, quaternion.RotateY(SkiCarrierRules.BoardMeshYawRad(board, BoardFlip)));
                    Write(c.Gear, pos, gearRot);
                }
                if (c.Poles != Entity.Null && Exists.Exists(c.Poles) && !Deleteds.HasComponent(c.Poles))
                {
                    // The poles: the grips in the hands, counter-rotated about the grips by the body's pitch (more where the snow allows), so
                    // the shafts point down and back to the snow instead of reading as a bar at chest height (RiderGearRules.PoleCounterRad)
                    float counter = RiderGearRules.PoleCounterRad(rot, normal, slopeShare * slopeDown + tilt, RiderGearRules.TipMarginM, hand);
                    RiderGearRules.CounterPose(pos, rot, counter, hand, out float3 polePos, out quaternion poleRot);
                    if (lie > 0f)
                    {
                        SkiCarrierRules.GearAxes(behind, ahead, normal, 0f, out float3 snowFwd, out float3 snowUp);
                        RiderGearRules.LyingPoles(pos, quaternion.LookRotationSafe(snowFwd, snowUp), out float3 lieAt, out quaternion lieRot);
                        polePos = math.lerp(polePos, lieAt, lie);
                        poleRot = math.slerp(poleRot, lieRot, lie);
                    }
                    Write(c.Poles, polePos, poleRot);   // the grips stay in the hands
                }
                c.Prev2 = c.Prev1;
                c.Prev1 = c.LastPos.xz;
                c.LastPos = pos;
                c.LastUp = p.Up;
                c.Trail.Push(pos, RealS);
                States[index] = c;
            }

            /// <summary>PhaseWalk: walking pace along the walk path, upright on the terrain; the gear in the carry pose.</summary>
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
                c.RibbonLift = SkierRibbonRules.Approach(c.RibbonLift, 0f, RibbonStep);   // a boot walk leaves the ribbon at the ramp rate
                pos.y = TerrainUtils.SampleHeight(ref Heights, pos) + c.RibbonLift;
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
                c.Trail.Push(pos, RealS);
            }

            /// <summary>A skier with a stop: it stands there until its time is over. Past the way back to its own line the stop is
            /// forgotten.</summary>
            private float Hold(ref CarrierState c, float s)
            {
                SkiStop at = c.Rest.At;
                if (c.S > at.S)
                {
                    if (c.S >= at.S + at.Out)
                        c.Rest = default;
                    return s;
                }
                if (s < at.S)
                    return s;
                if (c.Rest.Arrived <= 0f)
                    c.Rest.Arrived = math.max(1e-3f, ClockS);
                return ClockS < LeaveS(c) ? at.S : s;
            }

            /// <summary>When it goes on, on ClockS. Who fell gets up first.</summary>
            private static float LeaveS(in CarrierState c)
            {
                SkierRest r = c.Rest;
                float least = r.Kind == RestFall ? SkiStopRules.FallS(SkiPoseRules.Own(c.Body.Index, c.Body.Version)) : r.LeaveAt < 0f ? 0f : SkiStopRules.MinStandS;
                return math.clamp(math.abs(r.LeaveAt), r.Arrived + least, r.Arrived + SkiStopRules.MaxStandS);
            }

            /// <summary>What the skier keeps clear of around s.</summary>
            private ClearNear Near(in CarrierState c, float s)
            {
                ClearSlice at = c.Slice < ClearSlices.Length ? ClearSlices[c.Slice] : default;
                var clear = new PackedClear { Sections = ClearSections, Gaps = ClearGaps, First = at.First, Counts = at.Counts };
                ClearNear near = SkierClear.Near(ref clear, c.Line, c.Path, s);
                near.EaseM = c.EaseM;
                near.EaseSlope = c.EaseSlope;
                near.EaseS = c.EaseS;
                near.Stop = c.Rest.At;
                return near;
            }

            /// <summary>The ribbon lift the skier heads for at path arc s (plan point <paramref name="at"/>): the drawn surface at its lane on
            /// the spine part (SkierRibbonRules.MeshLift: the ribbon's own LiftAt), ramped out over the glide in and the lead-out; there,
            /// never under the drawn surface at the skier's own point (SkierRibbonRules.GlideLift); 0 where the spine has no drawn
            /// ribbon.</summary>
            private float RibbonTarget(ref PackedSpine spine, SpineSlice slice, in CarrierState c, float s, float2 at, in ClearNear near)
            {
                if (c.Slice < 0 || c.Slice >= RibbonSlices.Length)
                    return 0f;
                RibbonSlice rs = RibbonSlices[c.Slice];
                if (!rs.Drawn)
                    return 0f;
                float share = SkierRibbonRules.PathShare(s, c.Path.SStart, c.Path.SEnd);
                float on = math.clamp(s, c.Path.SStart, c.Path.SEnd);
                spine.Sample(on, out float2 e, out float2 tan, out float half);
                float depth;
                if (slice.Count < 2)
                    depth = slice.Count > 0 ? RibbonDepth[slice.Offset] : 0f;
                else
                {
                    SkiCarrierRules.Locate(on, slice.Step, slice.Count, spine.LengthM, out int i, out float t);
                    depth = math.lerp(RibbonDepth[slice.Offset + i], RibbonDepth[slice.Offset + i + 1], t);
                }
                float lane = 0f;
                if (share > 0f)
                {
                    float lateral = SkiCarrierRules.Lateral(c.Line, c.Path, on, SkiCarrierRules.UsableHalfWidth(half), near);
                    float offM = rs.TrailOffset(lateral), atM = rs.TrailArc(on, spine.LengthM);
                    lane = share * (rs.Bare ? SkierRibbonRules.BareLift(offM, atM, rs.Frame)
                                            : SkierRibbonRules.MeshLift(depth, half, offM, atM, rs.Frame, rs.Cols));
                }
                if (s >= c.Path.SStart && s <= c.Path.SEnd)
                    return lane;
                // off the spine: the drawn surface under the skier's own point, the stations' keep-clear holes as the ribbon lays them
                float2 place = rs.PlaceNear(at, e, tan, on, spine.LengthM);
                float glide = rs.Bare ? SkierRibbonRules.BareLift(place.x, place.y, rs.Frame)
                                      : SkierRibbonRules.GlideLift(depth, half, place.x, place.y, rs.Frame, rs.Cols, KeepDistance(at));
                return math.max(lane, glide);
            }

            /// <summary>The distance from plan point <paramref name="at"/> to the nearest lift station's solid ground (StationGround),
            /// m; negative inside, a large value with no station.</summary>
            private float KeepDistance(float2 at)
            {
                float d = 1e6f;
                for (int i = 0; i < KeepStations.Length; i++)
                    d = math.min(d, KeepStations[i].Distance(at));
                return d;
            }

            private void Write(Entity e, float3 pos, quaternion rot) =>
                GearPose.Write(ref Transforms, ref Interpolated, ref Culling, LocalBounds, e, pos, rot);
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
            public bool Lit;             // it has lights (the row's features): it takes skiers after sunset
            public bool Open = true;     // the player's open flag (catalog row): a closed run takes no skiers
            public bool Owed, Seen;
            public byte Source;          // SourceArea / SourceTrail / SourceBowl
            public Entity TrailSource;   // SkiTrail.m_Source (a converted run's old area), Null otherwise
            public RunFeatures Features;
            public readonly List<Spine> Spines = new List<Spine>();   // empty: no spine (the centerline failed, a bowl with no line)
            public AreaWork Area;        // a 1.0.x run area's spine on a worker (BuildOneRun); null for a trail or a bowl
        }

        /// <summary>A run area's spine (SkiAreaSpine.Of) on a worker, for the outline and top it started from.</summary>
        private sealed class AreaWork
        {
            public float2[] Outline;
            public float2 TopXZ;
            public System.Threading.Tasks.Task<SkiAreaSpine> Task;
        }

        /// <summary>One spine of a run (managed side): the run's centerline or trail spine, or one fall line of a bowl.</summary>
        private sealed class Spine
        {
            public int Id;
            public RunEntry Owner;
            public int Line;             // a bowl's fall line index, else 0
            public UniformSpine U;       // Pos == null: no spine
            public SpineBounds Bounds;   // U's chunk boxes (SpineNearest), built with U; null = the full scan
            public float Length, UsableRef;
            public int Slice = -1;
            public ClearTable Clear;     // the things in the way on it (SkierClearSystem); null = none known
            public RestGroup[] Groups;   // who stands at Clear.Rests (SkiCarrierSystem.Rest.cs)
            // trails (traffic): the spine runs against the points when Reversed; the trail's own length and the segments
            public bool Reversed;
            public float TrailLengthM;
            public int Segments;
            public float[] SegCapacity;  // comfortable skiers at once per segment (SkiRunGraphRules.SegmentCapacity)
            public double[] Acc;         // skier-frames per segment since the last push, and the frames they cover
            public double AccFrames;
            public float[] Load;         // the last load pushed (smoothed)
            // the graph (SkiCarrierSystem.Graph.cs)
            public int Graph = -1;       // index into m_GraphRuns, -1 = not in the graph yet
            public TrailShape GraphShape; // U as the graph's shape, made once: the geometry memo knows an unchanged spine by this object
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
        // (perf): every spine that starts at a top station, open or not (StartsAtTop). A closure or an opening only refilters it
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
        private double m_LastTimeS = -1.0, m_ClockS;   // m_ClockS: movement seconds since the load
        private readonly SkiCostRing m_CostRing = new SkiCostRing(CostSamples);
        // the OnUpdate sections of the "Skiers [cost] spike" line and the "sections" of skier read (SkiFrameCost)
        private const int SecPrefab = 0, SecRetire = 1, SecSpines = 2, SecAdopt = 3, SecEvents = 4, SecSchedule = 5, SecLog = 6, SecRoutes = 7;
        private readonly SkiFrameCost m_Sections = new SkiFrameCost("Skiers", "prefab", "retire", "spines", "adopt", "events", "schedule", "log", "routes");
        private readonly SkiSpineSplit m_SpineSplit = new SkiSpineSplit();   // the spines section's parts, for its spike line
        private readonly List<string> m_FrameLines = new List<string>();     // lines owed by the timed region, written after the timer
        private string m_StanceLine = "-";

        // dev (bridge op "skier")
        private bool m_DevEndless, m_DevSyncTiming;
        private double m_JobMs;

        // counters this load
        private int m_Started, m_NoRun, m_Laps, m_Home, m_LineFail, m_Lost, m_Gone, m_Held, m_ReleasedEvent, m_HostLine, m_HostReleased,
            m_Reprojected, m_Adopted, m_AdoptReleased, m_Retired, m_SpineBuilds, m_SpineFails, m_AreaWorkers;

        public SkiCarrierSystem()
        {
            m_Handoff = OnTopHandoff;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            TakeBootWalkTypes();   // FIRSTSYNC: SkiCarrierSystem.BootWalk.cs
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<Transform>(isReadOnly: false);
            GetComponentLookup<InterpolatedTransform>(isReadOnly: false);
            GetComponentLookup<CullingInfo>(isReadOnly: false);
            GetComponentLookup<PrefabData>(isReadOnly: true);
            GetComponentLookup<HumanData>(isReadOnly: true);
            GetBufferLookup<CharacterElement>(isReadOnly: true);
            GetComponentLookup<ObjectData>(isReadOnly: true);
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_TrailSnow = World.GetOrCreateSystemManaged<TrailSnowSystem>();
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();   // the boot walk's route obstacles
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
            CreateClear();
            m_RibbonDepth = new NativeList<float>(4096, Allocator.Persistent);
            m_RibbonSlices = new NativeList<RibbonSlice>(64, Allocator.Persistent);
            m_KeepStations = new NativeList<StationGround>(32, Allocator.Persistent);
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
                    DisposeClear();
                    m_RibbonDepth.Dispose();
                    m_RibbonSlices.Dispose();
                    m_KeepStations.Dispose();
                    m_Allocated = false;
                }
            }
            catch (Exception)
            {
                // teardown never throws
            }
            base.OnDestroy();
        }

        /// <summary>/: the system's call tree and its pure rules, compiled on a worker (SkiWarmUp) at the first Game-mode
        /// preload.</summary>
        private static readonly WarmWalk s_Warm = new WarmWalk("Skiers [warm]: the ski carrier system's call tree",
            typeof(SkiCarrierSystem), typeof(SkiRunGraphRules), typeof(SkiCarrierRules), typeof(SpineNearest), typeof(SkiAbilityRules), typeof(UniformSpine),
            typeof(BootWalkRules), typeof(LegMemo), typeof(LegKey));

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
                    s_Warm.Start();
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
            StartOver();
            if (m_Armed)
                SkiLog.Armed("Skiers", "Skiers: ARMED — skiers ski down the runs from the lift tops on ski carriers along the run centerline spines; " +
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
                ForgetClear();
                m_RibbonDepth.Clear();
                m_RibbonSlices.Clear();
                m_KeepStations.Clear();
            }
            m_RibbonKey = -1;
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
            m_CarrierArchetype = default;
            m_CarrierArchetypeTried = false;
            m_Skis = m_Board = m_PolesPrefab = default;
            m_StanceDone = m_GearResolved = m_AnyOwed = m_RepackOwed = false;
            m_SyncedRebuilds = -1;
            m_FrozenRowsLogged = 0;
            m_FrozenLine = null;
            m_LiftsRev = int.MinValue;
            m_Frame = m_AdoptFrames = 0;
            m_LastTimeS = -1.0;
            m_ClockS = 0.0;
            m_CostRing.Reset();
            m_Sections.Reset();
            m_Sections.Detail = m_SpineSplit.Text;
            m_DevEndless = m_DevSyncTiming = false;
            m_JobMs = 0;
            m_Started = m_NoRun = m_Laps = m_Home = m_LineFail = m_Lost = m_Gone = m_Held = m_ReleasedEvent = m_HostLine = m_HostReleased = 0;
            m_GlideShown = m_GlideHidden = m_XferShown = m_XferHidden = m_GlideDemoted = m_GlideUnhidden = 0;   // SkiCarrierSystem.Glide.cs
            Array.Clear(m_GlideHiddenBy, 0, m_GlideHiddenBy.Length);
            m_Reprojected = m_Adopted = m_AdoptReleased = m_Retired = m_SpineBuilds = m_SpineFails = m_AreaWorkers = 0;
            ForgetAbility();
            ForgetParty();
            ForgetRest();
            ForgetBootWalk();
            ForgetAdopt();
            m_Catches.Clear();   // entity indices are reused across loads
            m_SummaryLast = null;
            m_Caught = m_CatchNoHost = m_CatchRefused = 0;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiCarrierSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            m_Job.Complete();
            if (m_Armed && m_Disabled)
            {
                DrainWhileDisabled();
                RetryStep();
                return;
            }
            if (!m_Armed)
                return;
            if (m_RiderRestarts != m_Riders.Restarts)
            {
                StartWithRiders();
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_Sections.Start();
            try
            {
                m_Frame++;
                double timeS = ((double)m_Rendering.frameIndex + m_Rendering.frameTime) / 60.0;
                float dt = m_LastTimeS >= 0.0 ? (float)math.clamp(timeS - m_LastTimeS, 0.0, 0.5) : 0f;
                m_LastTimeS = timeS;
                m_ClockS += dt;
                if (!m_StanceDone)
                    SetUpPrefab();
                m_Sections.Lap(SecPrefab);
                RetireCarriers();
                m_Sections.Lap(SecRetire);
                DarkStep();
                m_SpineSplit.Clear();
                long tSpines = System.Diagnostics.Stopwatch.GetTimestamp();
                m_SpineWork = false;   // set by BuildOneRun and UpdateGraph (the adoption hold)
                m_BuiltRun = false;
                SyncSpines();
                long tGraph = System.Diagnostics.Stopwatch.GetTimestamp();
                m_SpineSplit.SyncMs = SkiFrameCost.TicksMs(tGraph - tSpines);
                UpdateGraph();
                long tFeed = System.Diagnostics.Stopwatch.GetTimestamp();
                m_SpineSplit.GraphMs = SkiFrameCost.TicksMs(tFeed - tGraph);
                MaybeLogLiftFeed();   // "Skiers [lifts]" when the graph or the lodges changed
                m_SpineSplit.FeedMs = SkiFrameCost.Ms(tFeed);
                m_Sections.Lap(SecSpines);
                AdvanceRoute();   // a boot walk route build under way takes its next step (SkiCarrierSystem.BootWalk.cs)
                m_Sections.Lap(SecRoutes);
                if (m_AdoptPending)
                    Adopt();
                m_Sections.Lap(SecAdopt);
                TakeClear();   // new things on the runs
                if (m_States.Length > 0)
                {
                    HandleEvents();
                    ShowGlided();   // a hidden glide that reached its spine shows again (SkiCarrierSystem.Glide.cs)
                    ApplySlideCatches();   // a daytime slide's caught skiers (SkiCarrierSystem.Slide.cs), before the job
                    SampleTraffic();
                    m_Sections.Lap(SecEvents);
                    if (m_States.Length > 0)
                    {
                        RefreshRibbon(false);   // the ribbon table follows the snow look and the "Snow on trails" option (SkiCarrierSystem.Ribbon.cs)
                        Schedule(dt);
                    }
                    m_Sections.Lap(SecSchedule);
                }
                m_Catches.Clear();   // a catch with no skier on the runs has nobody to catch
                ApplyPractice();   // once per finished skier per day, after HandleEvents released them
                PushTraffic();
                MaybeLogSpread();   // "Skiers [spread]" once a game hour while skiers ride
                if (m_Frame % SummaryEveryFrames == 0 && m_States.Length > 0)
                {
                    // The head stays verbatim (field scripts parse it). Without Measurement diagnostics the other clauses only when nonzero.
                    string head = $"Skiers: {m_States.Length - WalkersNow()} on the runs, {WalkersNow()} walking; started {m_Started}, laps {m_Laps}, home {m_Home}";
                    string tail = $" ({m_DeadEnd} at a run that " +
                                  $"leads nowhere, {m_RunOutHome} after a run-out), chained {m_Chained}, run-outs to a line {m_RunOutLap}, rehosted {m_Rehosted}, " +
                                  $"top transfers {m_Transfers} ({m_TransferLine} into a line, {m_TransferRefused} refused, {m_TransferReplanned} re-planned, " +
                                  $"{m_TransferReleased} released, {m_TransferLate} skipped for time), " +
                                  $"no run at the top {m_NoRun}, line refused {m_LineFail}, lost {m_Lost}, {BootWalkSummary()}, at frame {m_Simulation.frameIndex}; " +
                                  $"ability: {AbilitySummary()}; {RibbonSummary()}; {GlideSummary()}";
                    string line = SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn ? head + tail : SkiLogLine.Compact(head, tail);
                    if (SkiLogLine.Changed(line, ref m_SummaryLast))   // paused: the same numbers, no repeat
                        m_SummaryLine = line;
                }
            }
            catch (Exception e)
            {
                StopSkiers("", e);
            }
            m_Sections.Lap(SecLog);
            double ms = SkiFrameCost.Ms(t0);
            m_CostRing.Add(ms);
            m_Sections.End(ms, m_Simulation.frameIndex);
            FlushLoadLine();        // the adoption line, after the timer (no log line in a timed region)
            s_Warm.Flush();         // once per process, after the timer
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
                ClearSlices = m_ClearSlices.AsArray(),
                ClearSections = m_ClearSections.AsArray(),
                ClearGaps = m_ClearGaps.AsArray(),
                RibbonDepth = m_RibbonDepth.AsArray(),
                RibbonSlices = m_RibbonSlices.AsArray(),
                RibbonStep = SkierRibbonRules.MaxRateMps * dt,
                KeepStations = m_KeepStations.AsArray(),
                Heights = heights,
                Exists = GetEntityStorageInfoLookup(),
                Deleteds = GetComponentLookup<Deleted>(true),
                Vehicles = GetComponentLookup<CurrentVehicle>(true),
                Transforms = GetComponentLookup<Transform>(false),
                Interpolated = GetComponentLookup<InterpolatedTransform>(false),
                Culling = GetComponentLookup<CullingInfo>(false),
                LocalBounds = new Bounds3(new float3(-1f, 0f, -1f), new float3(1f, 2f, 1f)),
                DtS = dt,
                RealS = PickClock,
                HiddenRate = SkiPaceRules.HiddenRate,
                NearEnd = NearEndM,
                TiltRad = math.radians(SkiStance.TiltDeg),
                SlopeShare = SkiStance.SlopeShare,
                BoardYawDeg = SkiStance.BoardYawDeg,
                BoardFlip = SkiStance.BoardFlip,
                Posture = SkiStance.Working,
                ClockS = (float)m_ClockS,
                SkisCarry = BootWalkRules.CarryOffset(false),
                BoardCarry = BootWalkRules.CarryOffset(true),
                SkisCarryRot = BootWalkRules.CarryRotation(false, 0f),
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
                m_JobMs = SkiFrameCost.Ms(t0);
            }
        }

        // ================================================================ the prefab: stance and gear

        /// <summary>Once per load, when SkiSkierCarrierA is ready: the e-scooter prop ID on its ActivityLocationElement[0] (the Standing anchor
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
            // The boarders' carrier clip: relabeled once per load (OnGamePreload put the last load's relabel back).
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
            EntityQuery objects = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            GearPrefab FindGear(string name) => PrefabLookup.FindGear(m_Prefabs, objects, EntityManager, name);
            m_Skis = FindGear(SkisPrefabName);
            m_SkisCarry = FindGear(SkisCarryPrefabName);   // the clamped pair for the carry; a missing one = the worn pair
            m_Board = FindGear(BoardPrefabName);
            m_PolesPrefab = FindGear(PolesPrefabName);
            Mod.Log.Info($"Skiers [gear]: {SkisPrefabName} {(m_Skis.Prefab != Entity.Null ? "found" : "not loaded")}, " +
                         $"{SkisCarryPrefabName} {(m_SkisCarry.Prefab != Entity.Null ? "found" : "not loaded")}, {BoardPrefabName} {(m_Board.Prefab != Entity.Null ? "found" : "not loaded")}, " +
                         $"{PolesPrefabName} {(m_PolesPrefab.Prefab != Entity.Null ? "found" : "not loaded")} — one per rider, never saved; a missing piece is skipped");
        }

        /// <summary>EntityManager.CreateArchetype(NativeArray&lt;ComponentType&gt;), found by reflection once: a C# call to CreateArchetype with one
        /// argument also weighs its ReadOnlySpan overload, a type the compile references lack (CS0518). Null when not found.</summary>
        internal static MethodInfo NativeArchetypeOverload()   // SkiRiderSystem.TakeWarm.cs and PrefabLookup.FindGear too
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

        // ================================================================ spines

        /// <summary>Catalog rows -> runs at the catalog's cadence; at most one run's spines built per frame; the native arrays repacked
        /// after any change.</summary>
        private int m_SyncedHazards = int.MinValue;

        /// <summary>TrailSnowSystem.OpenVersion at the last sync. A snow-open flip re-reads every row's Open (RoutesSkiers)
        /// without waiting for a catalog rebuild, so a trail the signs rope off takes no new skier and a lift whose top it was then
        /// blocks (PublishTopBlocked at the open pass).</summary>
        private int m_SyncedSnow = int.MinValue;

        /// <summary>SkiSnowInjectionSystem.BowlRouteVersion at the last sync: a bowl's snow opened or closed it for the skiers.</summary>
        private int m_SyncedBowls = int.MinValue;
        private SkiSnowInjectionSystem m_BowlSnow;   // lazily: the bowls' measured state (BowlRoutes)

        /// <summary>TrailSystem.FrozenVersion at the last sync: the conversion froze or released old runs, so every old-run row's Open
        /// is read again (HazardRules.LegacyRoutesSkiers) without waiting for a catalog rebuild.</summary>
        private int m_SyncedFrozen = int.MinValue;

        private void SyncSpines()
        {
            if (m_Catalog.Rebuilds != m_SyncedRebuilds || TrailSnowSystem.OpenVersion != m_SyncedSnow || m_Trails.FrozenVersion != m_SyncedFrozen ||
                SkiSnowInjectionSystem.BowlRouteVersion != m_SyncedBowls)
            {
                m_SyncedBowls = SkiSnowInjectionSystem.BowlRouteVersion;
                m_SyncedRebuilds = m_Catalog.Rebuilds;
                m_SyncedSnow = TrailSnowSystem.OpenVersion;
                m_SyncedFrozen = m_Trails.FrozenVersion;
                if (SkiHazardSystem.Version != m_SyncedHazards)
                {
                    // a hazard reason moved (Control -> Danger keeps Open false): the top's timed wait is rebuilt now
                    m_SyncedHazards = SkiHazardSystem.Version;
                    m_TopCache.Clear();
                    OweOpenPass($"hazard version {m_SyncedHazards}");   // no geometry change
                }
                foreach (RunEntry run in m_RunList)
                    run.Seen = false;
                int rows = m_Catalog.RowCount;
                int frozenRows = 0;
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
                    bool open = RoutesSkiers(row, out bool frozenRow);
                    if (frozenRow)
                        frozenRows++;
                    bool lit = row.Features.Lights;   // the unlit tops (DaylightRules.TopUnlit)
                    if (run.Band != row.Band || run.Open != open || run.Lit != lit)
                    {
                        OweOpenPass(run.Open != open
                            ? $"\"{row.Name}\" {(open ? "opened" : "closed")}"
                            : run.Lit != lit ? $"\"{row.Name}\" lights {(lit ? "on" : "off")}"
                            : $"\"{row.Name}\" band {run.Band} -> {row.Band}");   // a flag, not a geometry change
                        run.Lit = lit;
                        run.Band = row.Band;
                        run.Open = open;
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
                if (frozenRows != m_FrozenRowsLogged)
                {
                    // written after the frame's timer (FlushLoadLine): never a log line in the timed region
                    m_FrozenLine = frozenRows > 0
                        ? $"Skiers [frozen]: {frozenRows} old run(s) wait for the conversion and take no new skier (skiers on them ski them out); " +
                          $"frozen set version {m_Trails.FrozenVersion}"
                        : $"Skiers [frozen]: no old run waits for the conversion now (was {m_FrozenRowsLogged}); every open run takes skiers again";
                    m_FrozenRowsLogged = frozenRows;
                }
            }
            for (int i = m_RunList.Count - 1; i >= 0; i--)
                if (!Live(m_RunList[i].Run))
                    DropRun(i);
            long tBuild = System.Diagnostics.Stopwatch.GetTimestamp();
            BuildOneRun();
            long tRepack = System.Diagnostics.Stopwatch.GetTimestamp();
            m_SpineSplit.RunBuildMs = SkiFrameCost.TicksMs(tRepack - tBuild);
            if (m_RepackOwed)
            {
                Repack();
                m_SpineSplit.RepackMs = SkiFrameCost.Ms(tRepack);
            }
        }

        /// <summary>The row's Open for the skier graph: the catalog's (the player's Close and a hazard) and a trail's snow, the snow-open bit
        /// or a bowl's measured state (HazardRules.RoutesSkiers, LiftBatch LH108-ROUTE). An old 1.0.x run (no SkiTrail) that the conversion keeps out of service
        /// (frozen until the player chooses) takes no new skier, the patrol's rule (HazardRules.LegacyRoutesSkiers, LiftBatch LH163-*).
        /// One component read per row, at a sync only.</summary>
        private bool RoutesSkiers(SkiRunCatalogSystem.RunRow row, out bool frozen)
        {
            frozen = false;
            if (row.Entity != Entity.Null && EntityManager.HasComponent<SkiTrail>(row.Entity))
            {
                SkiTrail trail = EntityManager.GetComponentData<SkiTrail>(row.Entity);
                return HazardRules.RoutesSkiers(row.Open, trail.m_Kind, trail.m_Flags, trail.m_Kind != TrailRules.TrailBowl || BowlRoutes(row.Entity));
            }
            frozen = row.Entity != Entity.Null && m_Trails.IsOutOfService(row.Entity);
            return HazardRules.LegacyRoutesSkiers(row.Open, frozen);
        }

        /// <summary>The old-run rows the last sync kept out of the graph (frozen), and the "Skiers [frozen]" line owed when that count
        /// changed (FlushLoadLine writes it after the timer).</summary>
        private int m_FrozenRowsLogged;
        private string m_FrozenLine;
        private string m_SummaryLine;   // the "Skiers:" summary, written after the frame's timer (FlushLoadLine)
        private string m_SummaryLast;   // the last summary written (SkiLogLine.Changed)

        private bool BowlRoutes(Entity bowl)
        {
            m_BowlSnow ??= World.GetExistingSystemManaged<SkiSnowInjectionSystem>();
            return m_BowlSnow == null || m_BowlSnow.BowlRoutes(bowl);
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
        /// run area from its outline's centerline, computed on a worker (AreaReady) and built here once it is done. Its skiers are
        /// re-projected. A run still on its worker stays owed, so the adoption waits for it as for any owed run.</summary>
        private void BuildOneRun()
        {
            if (!m_AnyOwed)
                return;
            RunEntry ready = null;
            foreach (RunEntry run in m_RunList)
            {
                if (!run.Owed)
                    continue;
                bool done = m_Trails.IsLiveTrail(run.Run) || AreaReady(run);   // AreaReady starts every owed area's worker
                if (done && ready == null)
                    ready = run;
            }
            if (ready != null)
                BuildRun(ready);
            m_AnyOwed = false;
            foreach (RunEntry other in m_RunList)
                if (other.Owed)
                {
                    m_AnyOwed = true;
                    break;
                }
        }

        /// <summary>A run area's spine is done on its worker. Starts the worker for the run's outline and top when none runs for them (a
        /// new run, a moved outline), and starts every owed area's worker in the same frame, so they run side by side.</summary>
        private bool AreaReady(RunEntry run)
        {
            AreaWork w = run.Area;
            if (w == null || !ReferenceEquals(w.Outline, run.Outline) || !w.TopXZ.Equals(run.TopXZ))
            {
                float2[] outline = run.Outline;
                float2 top = run.TopXZ;
                run.Area = new AreaWork { Outline = outline, TopXZ = top, Task = System.Threading.Tasks.Task.Run(() => SkiAreaSpine.Of(outline, top)) };
                m_AreaWorkers++;
                return false;
            }
            return w.Task.IsCompleted;
        }

        private void BuildRun(RunEntry run)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_BuiltRun = true;   // the graph waits for the next frame (UpdateGraph)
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
                        bool reversed = TrailRules.DrawnUphill(HeightAt(pts[0]), HeightAt(pts[pts.Length - 1]));   // ski downhill, whatever way it was drawn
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
                SkiAreaSpine area = TakeArea(run);
                if (area.Points == null)
                    fail = area.Fail.ToString();
                else
                    AddSpine(run, area.Points, area.Widths, 0, false, null, 0);
            }
            if (run.Spines.Count == 0)
            {
                m_SpineFails++;
                LogAfterFrame($"Skiers [spine]: run \"{run.Name}\" has no spine ({fail ?? "too short"}); no skiers on it until it changes");
            }
            RelistSpines($"run \"{run.Name}\" ({run.Run.Index}:{run.Run.Version}) has new spines ({run.Spines.Count})");
            Reproject(run);
            m_SpineWork = true;   // the adoption waits a frame (SkiCarrierRules.AdoptHolds)
            m_LastBuildRunMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>The worker's spine of a run area (AreaReady said done). A worker that threw throws here, on the main thread, so the
        /// system's catch handles it as it would a centerline that threw in the frame.</summary>
        private SkiAreaSpine TakeArea(RunEntry run)
        {
            System.Threading.Tasks.Task<SkiAreaSpine> task = run.Area.Task;
            run.Area = null;
            if (task.IsFaulted && task.Exception != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(task.Exception.GetBaseException()).Throw();
            return task.Result;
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
            sp.Bounds = SpineNearest.Bounds(ref sp.U);   // the nearest-arc reads skip far chunks (Adopt, StartsAtTop, Reproject, Rehost)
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
            PackClear();           // beside the slices (SkiCarrierSystem.Clear.cs)
            SpineRevision++;
            RefreshRibbon(true);   // the ribbon table is parallel to the samples (SkiCarrierSystem.Ribbon.cs)
            for (int i = 0; i < m_States.Length; i++)
            {
                CarrierState c = m_States[i];
                c.Slice = m_SpineById.TryGetValue(c.SpineId, out Spine sp) ? sp.Slice : -1;
                if (c.Phase == PhaseChain && !m_SpineById.ContainsKey(c.NextSpine))
                {
                    if ((c.Flags & FlagForkTurn) == 0 || !UndoForkTurn(ref c))
                    {
                        c.Phase = PhaseSki;   // the next run changed under it: decide again at the end
                        c.Decided = 0;
                    }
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
        /// starts at the spine's top and the skier continues at s. The carrier's m_Host follows the run (a load adopts it there). A branch
        /// taken at a fork (<paramref name="fork"/>) is entered at speed. The next fork ahead is armed (ArmFork).</summary>
        private void MoveOnto(ref CarrierState c, Spine sp, float s, bool chain, bool fork = false)
        {
            if (c.Run != sp.Run && Live(c.Carrier) && EntityManager.HasComponent<SkiCustodyVehicle>(c.Carrier))
                EntityManager.SetComponentData(c.Carrier, EntityManager.GetComponentData<SkiCustodyVehicle>(c.Carrier).WithHost(sp.Run));
            c.Run = sp.Run;
            c.SpineId = sp.Id;
            c.Slice = sp.Slice;
            float oldS = c.S;
            if (chain)
            {
                sp.U.Sample(s, out float2 entry, out _, out _);
                c.Path = SkiCarrierRules.EnterAt(s, sp.Length, c.LastPos.xz, entry, fork);
                c.S = c.Path.Begin;
            }
            else
            {
                c.Path = new SkiPath { SStart = 0f, SEnd = sp.Length, GlideFrom = c.LastPos.xz, GlideLen = 0f };
                c.S = s;
            }
            c.Line = SkiCarrierRules.FitToRun(c.Line, sp.UsableRef);
            c.EaseM = c.EaseSlope = 0f;
            c.StepOffM = 0f;   // the glide starts anew from here
            c.Phase = PhaseSki;
            c.Decided = 0;
            c.Flags = 0;
            c.GoneFrames = 0;
            if (!chain)
            {
                KeepPlace(ref c, sp);
                KeepRest(ref c, sp, oldS);
            }
            ArmFork(ref c, sp, chain ? s : c.S, chain);
            if (chain)
                PlanRest(ref c, sp);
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


        // ================================================================ the top handoff (the rider system calls it inside its Proximity pass)

        // the top hand-offs of this frame per top station (UnloadSlot): one carrier's riders unload in one frame
        private readonly Dictionary<Entity, (uint Frame, int Count)> m_UnloadSlots = new Dictionary<Entity, (uint, int)>();

        /// <summary>The order of this skier among the top hand-offs at <paramref name="topStation"/> in this frame (0 = the first).</summary>
        private int UnloadSlot(Entity topStation)
        {
            uint now = m_Simulation.frameIndex;
            int k = m_UnloadSlots.TryGetValue(topStation, out (uint Frame, int Count) at) && at.Frame == now ? at.Count : 0;
            if (m_UnloadSlots.Count > 256 && k == 0)
                m_UnloadSlots.Clear();   // old frames only: nothing to keep
            m_UnloadSlots[topStation] = (now, k + 1);
            return k;
        }

        /// <summary>The rider system's hook. True: the rider left its table (on a carrier now, or put out alone after a fault). Never throws.</summary>
        private bool OnTopHandoff(Entity creature, Entity topStation)
        {
            Entity carrier = Entity.Null, gear = Entity.Null, poles = Entity.Null;
            try
            {
                m_Riders.FaultAt("top");
                m_Job.Complete();
                if (!Enabled || !m_Armed || m_Disabled || !SkiSkierCarrier.Ready(EntityManager, m_CarrierPrefab) || !Live(creature) || !Live(topStation))
                    return false;
                s_Warm.Note("top handoff");
                List<Candidate> list = CandidatesAt(topStation);
                if (TryPatrolHandoff(creature, topStation, list, out bool patrolTaken))
                    return patrolTaken;   // a patroller sweeps the trail the sweep gives it (SkiCarrierSystem.Patrol.cs)
                NoteRide(creature, topStation);   // the lifts ridden today (SkiCarrierSystem.Spread.cs)
                EntityManager em = EntityManager;
                // the skill is read here, once per carrier, and frozen on it (SkiCarrierSystem.Ability.cs)
                int skill = SkillOf(creature, out uint hash);
                SkiLine baseLine = SkiAbilityRules.LineOf(skill, hash);
                byte ownTier = SkiAbilityRules.TierOf(skill);   // the day ledger counts the skier's own level, not the party's
                // a family member picks at the party's skill (the weakest member's) and skis at the party's pace; its own line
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
                GatherTransfers(topStation, creature, baseLine);   // other lifts' lines in reach of this top
                list = LitRoutes(list, LitTransfer());   // after sunset the lit ones (SkiCarrierSystem.Dark.cs)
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
                bool hasLevel = SkiResortDayRules.HasLevelTrail(m_BandScratch, ownTier);   // the day ledger's "a trail at its level here"
                // a route back to a lift first; the top transfers are more routes (with none, this is PickRoute).
                // inside the first class by weight (ceiling x crowd x novelty), seeded per lap: no saved RNG.
                RouteWeights(list, skill, creature);
                TransferWeights(skill);
                TopLiftFactors(creature, list);   // x the lift each route leads to (line, explore, stay; SkiLiftSpreadRules.LiftFactor)
                GlideFactors(SkiRiderSystem.Compose(em, creature).m_Position.xz, list);   // x GlideHiddenWeight where the glide would not read
                uint seed = SkiAbilityRules.PickSeed(hash, m_Simulation.frameIndex, SaltTop);
                TopPick pick;
                if (party != 0 && TryPartyPick(party, topStation, list, out pick))
                    m_PartyTopCached++;   // the party's route (the same chair, or the next one)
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
                    // At a mid station where the cabins run through, the skier stays seated: no way to ski, no line
                    bool transferred = m_Riders.StayUp(creature, topStation, m_XferBase[pick.Index]) || StartTransfer(creature, topStation, m_XferBase[pick.Index], baseLine, skill);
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
                carrier = CreateCarrier(sp.Run, pose, skill);
                if (!m_Riders.HandOff(creature, carrier, float3.zero, SkiStance.ActivityFor(line.Board)))
                {
                    em.AddComponent<Deleted>(carrier);   // empty: HandOff seated nobody on it
                    return false;
                }
                gear = CreateGear(pose, line);
                poles = CreatePoles(pose, line);
                var started = new CarrierState
                {
                    Carrier = carrier, Body = creature, Run = sp.Run, Gear = gear, Poles = poles,
                    Slice = sp.Slice, SpineId = sp.Id, Skill = skill,
                    // the riders of one carrier leave one after another (SkiCarrierRules.UnloadStartS), not side by side into one point
                    S = SkiCarrierRules.UnloadStartS(path.Begin, UnloadSlot(topStation)), Path = path, Line = line,
                    LastPos = composed.m_Position, LastUp = math.up(),
                    Prev1 = composed.m_Position.xz, Prev2 = composed.m_Position.xz,
                    StepOffM = m_Riders.StepOffM(topStation, composed.m_Position),
                };
                NoteGlide(ref started, path.GlideFrom, entry, false);   // hidden over a glide that does not read
                ArmFork(ref started, sp, TopForkFrom(sp, cand.SEntry, list), true);
                PlanRest(ref started, sp);
                m_States.Add(started);
                NoteRun(creature, sp);
                NoteTopPick(topStation, sp);
                m_Started++;
                NoteDaySkier(creature, topStation, ownTier, baseLine, hasLevel);
                return true;
            }
            catch (Exception e)
            {
                if (carrier == Entity.Null)
                    carrier = SkiCarrierUnder(creature);   // a transfer or a patrol start made it
                if (carrier != Entity.Null && !HasState(creature))
                    m_Retire.Add((carrier, creature, gear, poles));   // no state drives it: it goes once it is empty
                if (!m_Riders.PutOut(creature, "top", e, FaultPart.Skiers))
                    StopSkiers(" at the top", e);
                return true;
            }
        }

        /// <summary>The runs a skier can start from this top station: the spine's nearest point within GlideMaxM, at least MinRunM left
        /// below it, its terrain not above the station plus EntryAboveStationM; open runs only; a bowl's fall line only when that
        /// point lies in its top band (BowlTopBandShare: skiers enter a bowl at the top). Cached per station until a spine, a band or an
        /// open flag changes.</summary>
        private List<Candidate> CandidatesAt(Entity topStation)
        {
            if (m_TopCache.TryGetValue(topStation, out List<Candidate> list))
                return list;
            list = new List<Candidate>();
            m_TopCache[topStation] = list;
            foreach (Candidate k in TopReachAt(topStation))   // a closure refilters, it never re-measures
                if (k.Spine.Owner.Open)
                    list.Add(k);
            return list;
        }

        /// <summary>(perf): every spine that starts a run at this top station, open or not (StartsAtTop), in spine order. Cached until a
        /// spine, a lift or the terrain changes (a graph geometry build, RelistSpines). Empty for a station that is gone.</summary>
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

        /// <summary>The trails and painted runs that start at this top station, open or not (TBarTrackSystem). Main thread.</summary>
        internal IEnumerable<(Entity Run, bool Painted, bool Open)> TrailsAtTop(Entity topStation)
        {
            foreach (Candidate k in TopReachAt(topStation))
                yield return (k.Spine.Owner.Run, k.Spine.Owner.Source == SourceArea, k.Spine.Owner.Open);
        }

        /// <summary>How many of them there are and how many are open, without an allocation (SkiSeasonReportSystem). Main thread.</summary>
        internal void TrailCountAtTop(Entity topStation, out int trails, out int open)
        {
            List<Candidate> list = TopReachAt(topStation);
            trails = list.Count;
            open = 0;
            foreach (Candidate k in list)
                if (k.Spine.Owner.Open)
                    open++;
        }

        /// <summary>The one reach test of CandidatesAt and CountAtTop (a drift between them would block or free a lift silently): the spine
        /// starts a run from a top station at <paramref name="top"/>, open or not. <paramref name="s"/> = the entry arc.</summary>
        private bool StartsAtTop(Spine sp, float3 top, ref TerrainHeightData heights, out float s)
        {
            s = 0f;
            if (sp.U.Pos == null || sp.Slice < 0)
                return false;
            // a spine whose box lies beyond GlideMaxM is out without a scan (the same false the scan gives: SpineNearest.Beyond)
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
                if (TerrainUtils.SampleHeight(ref heights, new float3(p.x, 0f, p.y)) > top.y + SkiCarrierRules.EntryAboveStationM)
                    return false;
            }
            return true;
        }

        /// <summary>CandidatesAt's test (StartsAtTop) without the open filter: <paramref name="all"/> runs a skier could start
        /// from this top station whatever their state, <paramref name="open"/> of them open (= CandidatesAt's count). Main thread, at a
        /// graph build only (HazardRules.TopBlocksBoarding).</summary>
        private void CountAtTop(Entity topStation, out int all, out int open, out int timed, out int unlit, out uint opensAt, out uint litOpensAt)
        {
            all = open = timed = unlit = 0;
            opensAt = litOpensAt = 0u;   // the first end of a timed control (LineWaitRules.OpensSoon)
            if (!Live(topStation) || !EntityManager.HasComponent<Transform>(topStation))
                return;
            foreach (Candidate k in TopReachAt(topStation))   // the cached reach, no NearestArc per closure
            {
                // the pure tally (HazardRules.TallyTopRun, LiftBatch LD-H-12). A player-closed trail stays in the reach with Open false.
                // closed only by a timed morning Control: it opens by itself (read only for a closed run).
                bool runOpen = k.Spine.Owner.Open;
                bool closedTimed = !runOpen && TrailRunSource.ClosedOnlyTimed(EntityManager, k.Spine.Owner.Run);
                HazardRules.TallyTopRun(runOpen, closedTimed, ref all, ref open, ref timed);
                if (closedTimed)
                {
                    uint ends = TrailRunSource.ControlEndsAt(EntityManager, k.Spine.Owner.Run);
                    opensAt = SkiRunGraphRules.EarlierOpening(opensAt, ends);
                    if (k.Spine.Owner.Lit)
                        litOpensAt = SkiRunGraphRules.EarlierOpening(litOpensAt, ends);
                }
                if (runOpen && !k.Spine.Owner.Lit)
                    unlit++;   // the sunset rule (DaylightRules.TopUnlit)
            }
        }

        /// <summary>Ski carriers on <paramref name="run"/> now (any phase: skiing, gliding in, chaining on). The slide gate
        /// waits while any is there: a slide happens only on an empty trail. Main thread; completes the move job.</summary>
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
        /// SkiCustodyVehicle(kind 6, m_Host = the run, m_Aux = the skier's frozen skill + 1). No LivePath: vanilla saves it with its
        /// rider.</summary>
        private Entity CreateCarrier(Entity run, Transform pose, int skill)
        {
            EntityManager em = EntityManager;
            EntityArchetype live = CarrierArchetype(em);
            Entity carrier;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                em.CreateEntity(live.Valid ? live : em.GetComponentData<ObjectData>(m_CarrierPrefab).m_Archetype, one);
                carrier = one[0];
            }
            // SPARE-OK: a new carrier, a new marker
            var marker = new SkiCustodyVehicle(SkiCustodyRules.KindSkiCarrier, run).WithAux(math.clamp(skill, 0, SkiAbilityRules.SkillMax) + 1);
            if (live.Valid)
                em.SetComponentData(carrier, marker);   // one structural change: the archetype has every change below
            else
            {
                em.RemoveComponent<Static>(carrier);   // SAVED-OK: a carrier holds its rider, vanilla saves both (NEVERSAVED)
                if (em.HasComponent<Owner>(carrier))
                    em.RemoveComponent<Owner>(carrier);   // ownerless: no Owner component at all
                em.AddComponent<Stopped>(carrier);
                em.AddComponent<Unspawned>(carrier);
                em.AddComponent<AmusementRideCart>(carrier);
                em.AddComponentData(carrier, marker);
            }
            EntityManager.Set(carrier, new PrefabRef(m_CarrierPrefab));
            EntityManager.Set(carrier, pose);
            EntityManager.Set(carrier, new InterpolatedTransform(pose));
            return carrier;
        }

        private EntityArchetype m_CarrierArchetype;   // CarrierArchetype (default: CreateCarrier takes seven structural changes)
        private bool m_CarrierArchetypeTried;          // made once per load (CreateArchetype waits for the jobs in flight like a change)

        /// <summary>The carrier archetype: the prefab's minus Static and Owner, plus Stopped, Unspawned, AmusementRideCart, SkiCustodyVehicle
        /// and InterpolatedTransform (CreateCarrier sets it: in the archetype that set is no extra change), so CreateCarrier makes a carrier in one structural change instead of seven (every one of them waited for the
        /// jobs scheduled since the last). Made at the first carrier of a load; default on any failure (the old path then runs).</summary>
        private EntityArchetype CarrierArchetype(EntityManager em)
        {
            if (m_CarrierArchetypeTried)
                return m_CarrierArchetype;
            m_CarrierArchetypeTried = true;
            m_CarrierArchetype = default;
            try
            {
                EntityArchetype prefab = em.GetComponentData<ObjectData>(m_CarrierPrefab).m_Archetype;
                MethodInfo create = NativeArchetypeOverload();
                if (!prefab.Valid || create == null)
                    return default;
                using (NativeArray<ComponentType> types = prefab.GetComponentTypes(Allocator.Temp))
                {
                    var list = new List<ComponentType>(types.Length + 4);
                    TypeIndex owner = ComponentType.ReadWrite<Owner>().TypeIndex;
                    foreach (ComponentType t in types)
                        if (t.TypeIndex != owner)
                            list.Add(t);   // ownerless: no Owner component at all
                    List<ComponentType> swapped = SkiCarrierRules.SwapTypes(list, t => t.TypeIndex, ComponentType.ReadWrite<Static>(), // SAVED-OK: a carrier holds its rider, vanilla saves both (NEVERSAVED)
                        new[] { ComponentType.ReadWrite<Stopped>(), ComponentType.ReadWrite<Unspawned>(), ComponentType.ReadWrite<AmusementRideCart>(),
                            ComponentType.ReadWrite<SkiCustodyVehicle>(), ComponentType.ReadWrite<InterpolatedTransform>() });
                    using (var native = new NativeArray<ComponentType>(swapped.ToArray(), Allocator.Temp))
                        m_CarrierArchetype = (EntityArchetype)create.Invoke(em, new object[] { native });
                }
            }
            catch (Exception)
            {
                m_CarrierArchetype = default;
            }
            return m_CarrierArchetype;
        }

        /// <summary>The gear seam: the skis (a skier) or the board (a boarder) when that prefab is loaded, else Null.</summary>
        private Entity CreateGear(Transform pose, SkiLine line) =>
            CreateGearOf(line.Board == SkiCarrierRules.BoardNone ? m_Skis : m_Board, pose, line.GearSeed);

        /// <summary>The gear of a WALKER. A skier on foot carries the pair clamped base to base (SkiSkierSkisCarry, one bundle) when that
        /// prefab is loaded, else the worn pair as before. A boarder's board is the same prefab in every phase. None on a walk to
        /// or from a lift (<paramref name="station"/>, its base) whose area is closed for the season: a summer sightseer walks to the tram
        /// with empty hands (SkiRiderSystem.SeasonClosedStation).</summary>
        private Entity CreateWalkGear(Transform pose, SkiLine line, Entity station) =>
            m_Riders.SeasonClosedStation(station) ? Entity.Null :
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
            bool live = kind.Live.Valid;   // the swapped archetype, one structural change (GearPrefab.Live)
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
            EntityManager.Set(gear, new PrefabRef(kind.Prefab));
            EntityManager.Set(gear, pose);
            EntityManager.Set(gear, new InterpolatedTransform(pose));
            EntityManager.Set(gear, new PseudoRandomSeed(seed));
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
                Entity guarded = m_States[i].Body;
                try
                {
                    m_Riders.FaultAt("trail");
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
                        // no run under a boot walk; its station or lodge is checked every frame (SkiCarrierSystem.BootWalk.cs)
                        if (WalkEvents(ref c, deleteAll))
                            m_States[i] = c;
                        else
                            Remove(i, c);
                        continue;
                    }
                    if (c.Phase == PhaseTransfer)
                    {
                        // no run under a transfer; its target base is checked every frame (one Live per transfer state)
                        if (TransferEvents(ref c, deleteAll))
                            m_States[i] = c;
                        else
                            Remove(i, c);
                        continue;
                    }
                    bool runStands = m_Runs.TryGetValue(c.Run, out RunEntry run);   // SyncSpines dropped every dead run this frame
                    if (!runStands || !m_SpineById.TryGetValue(c.SpineId, out Spine sp))
                    {
                        // the run left (deleted, converted, split) or its spine is being rebuilt. The skier holds still for up to
                        // SuccessorWaitFrames while the successor's spine builds (a conversion's trails, a split's tail), then moves onto the
                        // spine it stands on (Rehost); else, and at once with Delete all, the run-gone rule (the bottom line, else released).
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
                    if (c.Rest.Kind != RestNone && RestEvents(ref c, i, sp))
                        m_States[i] = c;
                    if ((c.Flags & FlagFork) != 0)
                    {
                        DecideFork(ref c, sp);   // the one choice at this fork: stay, or leave the run there for a branch
                        m_States[i] = c;
                    }
                    if ((c.Flags & (FlagNearEnd | FlagAtEnd)) != 0 && c.Decided == 0)
                    {
                        long d0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        Decide(ref c);
                        m_States[i] = c;
                        SkiWaitProbe.DecideMs += SkiFrameCost.Ms(d0);
                        SkiWaitProbe.Decides++;
                    }
                    if ((c.Flags & FlagAtEnd) != 0 && c.Decided != 0)
                    {
                        long f0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        if (Finish(ref c))
                            m_States[i] = c;   // chained onto the next run: still skiing
                        else
                            Remove(i, c);
                        SkiWaitProbe.FinishMs += SkiFrameCost.Ms(f0);
                        SkiWaitProbe.Finishes++;
                    }
                }
                catch (Exception e)
                {
                    PutSkierOut(i, guarded, "trail", e);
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
        /// on); Release = the rider system's release. True when held (the state now names the new carrier).</summary>
        private bool OnCarrierGone(ref CarrierState c, bool deleteAll)
        {
            m_Gone++;
            EntityManager em = EntityManager;
            bool seated = SeatedOn(c.Body, c.Carrier);   // a carrier already destroyed still names the rider's CurrentVehicle: release it
            if (!seated)
                return false;   // the rider went with it (citizen gone) or was taken: nothing to hold
            // a transfer's carrier is hosted by the target base; a boot walk's by its base (to the line, to lunch) or its lodge (home)
            Entity host = c.Phase == PhaseTransfer ? c.Base : c.Phase == PhaseWalk ? (c.WalkKind == WalkHome ? c.From : c.Base) : c.Run;
            bool walk = c.Phase == PhaseWalk;
            CustodyOutcome o = SkiCustodyRules.Decide(CustodyState.SkiCarrier, CustodyEvent.CarrierDeleted, Live(host), deleteAll);
            if (o == CustodyOutcome.Hold && SkiSkierCarrier.Ready(em, m_CarrierPrefab))
            {
                Transform pose = em.HasComponent<Transform>(c.Carrier) ? em.GetComponentData<Transform>(c.Carrier) : new Transform(c.LastPos, quaternion.identity);
                Entity carrier = CreateCarrier(host, pose, c.Skill);   // the frozen skill moves with the skier
                HandTo(c.Body, carrier, c.Line.Board, walk);
                if (c.Gear != Entity.Null && Live(c.Gear))
                    em.AddComponent<Deleted>(c.Gear);   // gear carries nobody
                if (c.Poles != Entity.Null && Live(c.Poles))
                    em.AddComponent<Deleted>(c.Poles);
                c.Gear = walk && (c.Flags & FlagWalkHidden) != 0 ? Entity.Null : walk ? CreateWalkGear(pose, c.Line, c.Base) : CreateGear(pose, c.Line);   // hidden at the door: none
                c.Poles = walk ? Entity.Null : CreatePoles(pose, c.Line);   // a walker carries no poles
                if (c.Hidden != 0)
                    SetRiderHidden(c, true);   // the new gear of a hidden glide hides with it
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

        /// <summary>The budget one more lap through the lift at <paramref name="bottom"/> needs before the deadline (SkiCarrierRules.LapBudgetFrames:
        /// its line now and the part of its ride past the grace); an unknown lift never fits.</summary>
        private uint LapBudgetAt(Entity bottom) =>
            LiftNumbersAt(bottom, out float liftLen, out float speed, out float wait)
                ? SkiCarrierRules.LapBudgetFrames(wait, liftLen, speed)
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
                float own = SkiRiderSystem.SpeedOf(loop);
                if (own > 0f)
                    speed = own;
                // At the lift's live ride pitch (loop / carriers riding, as the hub shows; SkiRiderSystem.Pitch.cs)
                waitS = m_Riders.LineWaitAtS(loop, m_Riders.RidersOf(bottom, CustodyState.Line), liftLen);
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

        /// <summary>Skiers switched off must not stay seated on their carriers (EngagedInActivity: no
        /// work, no trips until a reload). Once, on the frame after the exception (the state list is consistent again, the job completed):
        /// every skier goes through the rider system's ReleaseFromCarrier (the vanilla release, works while the rider system is off; a day skier's day ends as at a run's
        /// end), each in its own try so one bad skier cannot stop the rest; every carrier goes to the retire list. Then the heal stops keeping
        /// skiers on our carriers and runs a pass at once (SkiCustodyHeal.NoteCustodyOff): the backstop for a release that threw. One log
        /// line with the counts. Every later frame only retires the emptied carriers (never one with a seated creature). Never throws.</summary>
        private void DrainWhileDisabled()
        {
            if (m_DrainOwed)
            {
                m_DrainOwed = false;
                int released = 0, gone = 0, failed = 0;
                var failures = new HashSet<string>();   // each different failure once with its stack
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
                            failures.Add(ex.ToString());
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
                    failures.Add(ex.ToString());
                }
                foreach (string failure in failures)
                    Mod.Log.Error($"!!! Skiers [disable] EXCEPTION in a release, left to the heal:\n{failure}");
                Mod.Log.Error($"Skiers [disable]: released {released} skier(s) from their ski carriers through the release path, {gone} already off, " +
                              $"{failed} failed (left to SkiCustodyHeal's pass); " +
                              $"{m_Retire.Count} carrier(s) to retire, at frame {m_Simulation.frameIndex}");
            }
            if (m_Retire.Count == 0)
                return;
            try
            {
                RetireCarriers();
            }
            catch (Exception e)
            {
                m_Retire.Clear();   // a load clears the carriers (ClearSystem), a new start deletes the empty ones (AdoptOne)
                if (m_Riders.Faults.FirstTime(e))
                    Mod.Log.Error($"!!! Skiers [disable] EXCEPTION in the end of the empty carriers:\n{e}");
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

        /// <summary>The handoff primitive (the rider system's "hand"): one Set of CurrentVehicle + Relative + RidePassengerAnimation (the stance).</summary>
        private void HandTo(Entity body, Entity vehicle, byte board, bool walk = false)
        {
            EntityManager em = EntityManager;
            em.SetComponentData(body, new CurrentVehicle(vehicle, CreatureVehicleFlags.Ready));   // SEAT-OK: a hand from a chair or carrier of the rider system
            SkiRiderSystem.Place(em, body, new Relative { m_Position = float3.zero, m_Rotation = quaternion.identity, m_BoneIndex = new int3(0, -1, -1) });
            if (em.HasComponent<RidePassengerAnimation>(body))
                em.SetComponentData(body, new RidePassengerAnimation
                {
                    m_Activity = (byte)(walk ? ActivityType.Standing : SkiStance.ActivityFor(board)),   // a boot walker stands
                });
        }

        // ================================================================ adoption at load

        /// <summary>Rebuilds the state from the save: every kind-6 carrier with a resident seated in it, its run from m_Host, its arc from the
        /// carrier's Transform. Waits for the spines (AdoptWaitFrames at most). Empty kind-6 carriers are deleted; a skier whose run has no
        /// spine is released.
        /// The adoption holds and runs in steps. A frame that built a run's spines or the run graph does not start the adoption
        /// (SkiCarrierRules.AdoptHolds, MaxAdoptHolds frames at most). The first adoption frame takes a snapshot of the save's ski carriers
        /// and their seated bodies (BeginAdopt); every adoption frame then adopts carriers until its step passes AdoptStepMs
        /// (AdoptStepGoesOn, one carrier at least), the rest on the next frames. A carrier not adopted yet keeps its skier seated where the
        /// save put it (the heal keeps a kind-6 rider whose m_Host stands, SkiCustodyHeal.Keeps), as before the first adoption frame; each
        /// step checks it again (gone: skipped; nobody seated: deleted). New skiers handed over meanwhile are in m_States and never in the
        /// snapshot. A run edit pauses the steps (m_AnyOwed) as it held the start. The "Skiers [load]" line names the frames and the steps'
        /// ms, written after the frame's timer.</summary>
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

        /// <summary>The snapshot of the load's adoption: every kind-6 carrier of ours (no placeholder) and the creature seated in
        /// each.</summary>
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
                    if (marks[i].m_Kind == SkiCustodyRules.KindSkiCarrier && !EntityManager.IsPlaceholder(marked[i]))
                        m_AdoptQueue.Add(marked[i]);
            m_AdoptNext = 0;
            m_AdoptStartFrame = m_Simulation.frameIndex;
            m_AdoptSnapMs = SkiFrameCost.Ms(t0);
            s_Warm.Note("adoption");
        }

        /// <summary>One adoption step (Adopt's summary). The last step ends the adoption and leaves the "Skiers [load]" line.</summary>
        private void AdoptStep()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int done = 0;
            while (m_AdoptNext < m_AdoptQueue.Count && SkiCarrierRules.AdoptStepGoesOn(SkiFrameCost.Ms(t0), done))
            {
                Entity v = m_AdoptQueue[m_AdoptNext++];
                done++;
                try
                {
                    AdoptOne(v);
                }
                catch (Exception e)
                {
                    if (!m_AdoptBodyOf.TryGetValue(v, out Entity body))
                        throw;
                    if (!HasState(body))
                        m_Retire.Add((v, body, Entity.Null, Entity.Null));
                    PutSkierOut(-1, body, "load", e);
                }
            }
            double ms = SkiFrameCost.Ms(t0);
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
                $"spine), {m_AdoptEmptied} empty ski carriers deleted; adoption steps: {m_AdoptQueue.Count} carrier(s) in {m_AdoptSteps} step(s) over frames ") +
                FormattableString.Invariant(
                $"{m_AdoptStartFrame}-{m_Simulation.frameIndex}, snapshot {m_AdoptSnapMs:F2} ms, steps {m_AdoptStepsMs:F2} ms in all, at most ") +
                FormattableString.Invariant(
                $"{m_AdoptStepMaxMs:F2} ms in one (step cap {SkiCarrierRules.AdoptStepMs:F1} ms), {m_AdoptHolds} frame(s) held for spine work, ") +
                FormattableString.Invariant($"{m_AdoptGone} gone before their step");
            m_AdoptQueue = null;
            m_AdoptBodyOf = null;
        }

        /// <summary>The adoption of one carrier of the snapshot (the loop body of the adoption, plus the checks a later frame needs).</summary>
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
                m_AdoptCount++;   // a boot walker (Standing, m_Host no run): resumed to its line or released at its lodge
                return;
            }
            Spine sp = null;
            float s = 0f, bestD = float.MaxValue;
            if (m_Runs.TryGetValue(mark.m_Host, out RunEntry hostRun))
                foreach (Spine cand in hostRun.Spines)
                {
                    if (cand.U.Pos == null || cand.Slice < 0)
                        continue;
                    float cs = SpineNearest.NearestArc(ref cand.U, cand.Bounds, t.m_Position.xz, out float cd);   // far chunks skipped
                    if (cd < bestD)
                    {
                        bestD = cd;
                        s = cs;
                        sp = cand;
                    }
                }
            if (sp == null && AdoptTransfer(v, mark, body, mark.m_Host, t))
            {
                m_Riders.NoteAdoptedSkier(body);   // its day back in the books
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
            int skill = AdoptSkill(v, mark, body, out uint hash);   // the skill frozen at the handoff, not today's
            SkiLine line = SkiCarrierRules.FitToRun(SkiAbilityRules.LineOf(skill, hash), sp.UsableRef);
            if (em.HasComponent<RidePassengerAnimation>(body))
                em.SetComponentData(body, new RidePassengerAnimation { m_Activity = (byte)SkiStance.ActivityFor(line.Board) });
            var adopted = new CarrierState
            {
                Carrier = v, Body = body, Run = sp.Run, Gear = CreateGear(t, line), Poles = CreatePoles(t, line), Slice = sp.Slice, SpineId = sp.Id, S = s,
                Skill = skill,
                Path = new SkiPath { SStart = 0f, SEnd = sp.Length, GlideFrom = t.m_Position.xz },
                Line = line, LastPos = t.m_Position, LastUp = math.up(), Prev1 = t.m_Position.xz, Prev2 = t.m_Position.xz,
            };
            KeepPlace(ref adopted, sp);
            ArmFork(ref adopted, sp, s, false);   // the forks still ahead (the fork state is never saved)
            m_States.Add(adopted);
            SetHidden(body, false);   // on its spine: shown (Unspawned is saved; a save taken mid-glide kept the hidden body)
            m_Riders.NoteAdoptedSkier(body);   // its day back in the books
            m_AdoptCount++;
        }

        // the adoption in steps (Adopt). Reset per load (ForgetAdopt).
        private List<Entity> m_AdoptQueue;
        private Dictionary<Entity, Entity> m_AdoptBodyOf;
        private int m_AdoptNext, m_AdoptHolds, m_AdoptSteps, m_AdoptCount, m_AdoptEmptied, m_AdoptReleasedNow, m_AdoptGone;
        private uint m_AdoptStartFrame;
        private double m_AdoptSnapMs, m_AdoptStepsMs, m_AdoptStepMaxMs;
        private bool m_SpineWork;      // this frame built a run's spines or ran the run graph (BuildOneRun, UpdateGraph)
        private bool m_BuiltRun;       // this frame built a run's spines: the graph runs on the next frame
        private double m_LastBuildRunMs;   // the last BuildRun (the "Skiers [rebuild]" line)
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

        /// <summary>A line from the timed region, written after the frame's timer (FlushLoadLine) in the order owed. A log write is a
        /// synchronous file write and Flush under the logger's lock (Colossal.Logging UnityLogger.Internal_WriteStream).</summary>
        private void LogAfterFrame(string line) => m_FrameLines.Add(line);

        /// <summary>The lines owed by the frame, then the summary, the frozen and the adoption lines.</summary>
        private void FlushLoadLine()
        {
            for (int i = 0; i < m_FrameLines.Count; i++)
                Mod.Log.Info(m_FrameLines[i]);
            m_FrameLines.Clear();
            if (m_SummaryLine != null)
            {
                Mod.Log.Info(m_SummaryLine);
                m_SummaryLine = null;
            }
            if (m_FrozenLine != null)
            {
                Mod.Log.Info(m_FrozenLine);
                m_FrozenLine = null;
            }
            if (m_LoadLine == null)
                return;
            Mod.Log.Info(m_LoadLine);
            m_LoadLine = null;
        }

        /// <summary>A saved skier mid-transfer (its carrier's m_Host is a lift's base station, not a run) resumes the glide from the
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
            var adopted = new CarrierState
            {
                Carrier = carrier, Body = body, Run = Entity.Null, Base = host, From = Entity.Null,
                Gear = CreateGear(at, line), Poles = CreatePoles(at, line), Slice = -1, SpineId = 0, Skill = skill,
                Phase = PhaseTransfer, Decided = 1, S = 0f, CruiseMps = SkiCarrierRules.TransferCruiseMps(line.SpeedMps, HeightAt(from) - HeightAt(gate), len),
                Path = new SkiPath { GlideFrom = from, OutTo = gate, OutLen = len },
                Line = line, LastPos = at.m_Position, LastUp = math.up(), Prev1 = from, Prev2 = from,
            };
            NoteGlide(ref adopted, from, gate, true);   // hidden or shown by the rest of its glide (Unspawned is saved)
            m_States.Add(adopted);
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

        /// <summary>Every skier with its carrier and what its body shows, for SkiRiderComposeSystem's drawn-pose pass. By reference: a
        /// state is large, and the list's indexer copies it.</summary>
        internal void CopySeated(NativeList<Entity> bodies, NativeList<Entity> vehicles, NativeList<SkierLook> looks)
        {
            m_Job.Complete();
            for (int i = 0; i < m_States.Length; i++)
            {
                ref CarrierState c = ref m_States.ElementAt(i);
                bodies.Add(c.Body);
                vehicles.Add(c.Carrier);
                looks.Add(c.Look);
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
            m_CostRing.Percentiles(out double p50, out double p95, out double max);
            var sb = new StringBuilder();
            sb.Append("{\"skiers\":").Append(m_States.Length).Append(",\"skiing\":").Append(ski).Append(",\"gliding\":").Append(glide)
              .Append(",\"leadOut\":").Append(lead).Append(",\"goingHome\":").Append(home).Append(",\"chaining\":").Append(chain)
              .Append(",\"runOutHome\":").Append(homeOut).Append(",\"transferring\":").Append(transfer).Append(",\"walking\":").Append(walking)
              .Append(BootWalkCounters()).Append(",\"waiting\":").Append(waiting).Append(",\"spines\":").Append(m_Slices.Length)
              .Append(",\"runs\":").Append(m_RunList.Count).Append(",\"spineBuilds\":").Append(m_SpineBuilds).Append(",\"spineFails\":").Append(m_SpineFails).Append(",\"areaWorkers\":").Append(m_AreaWorkers)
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
              .Append(FormattableString.Invariant($",\"costP50\":{p50:F4},\"costP95\":{p95:F4},\"costMax\":{max:F4},\"costSamples\":{m_CostRing.Count},\"jobMs\":{m_JobMs:F4},")).Append(m_Sections.Json()).Append('}');   // not "F4}}}": inside a format item "}}" joins the format string (invalid JSON)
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
                if (sp.Outline != null && !RingMath.Inside(sp.Outline, c.LastPos.xz))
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

        private bool Live(Entity e) => EntityManager.Live(e);
    }
}
