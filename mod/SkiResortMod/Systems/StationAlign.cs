// Pure geometry of the station alignment aid (read-only guide + readout + an "aligned" state at 0.5 m / 0.5 deg). Consumers:
// SkiStationAlignSystem, SkiLiftTooltipSystem (readout), LiftCensus (per-row AlignKnown / AlignOffsetM / AlignYawDeg),
// StationFacingRefusalSystem (AttachesBackward / LineEnds), tests/LiftBatch.
// StubTipLocalZ aliases the pure SkiCatalog.cs, so SkiCatalog.cs is linked wherever this file is. The stub tip is per station row:
// StubTip(position, rotation, StationDef.StubTipLocalZ) (-16 detachable / gondola, -12 fixed-grip and tram). The 2-argument overload is -12.
// Also the pure up-lane rule of the loop cache: UpLaneIsSecond (chain A = the cable on the RIGHT looking uphill).
// Left-handed world: lateral > 0 = the subject's tip is LEFT of the partner's axis. Yaw > 0 = its stub is turned COUNTER-CLOCKWISE.
// Pure file: System, System.Collections.Generic, Unity.Mathematics only (tests/SlopeBatch host rule) plus the shared pure EntityRef.
// Engine notes: EngineNotes/StationAlign.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class StationAlign
    {
        /// <summary>Station-local z of the HV stub's outer node (the line's connection point): SkiTopStationBuilding.Prefab:86 /
        /// SkiBaseStationBuilding.Prefab:92 (curve point d). An alias of SkiCatalog.StubTipLocalZ (every StationDef carries the same
        /// value. See CatalogTests CT-6).</summary>
        public const float StubTipLocalZ = SkiCatalog.StubTipLocalZ;

        /// <summary>Offset tolerance, meters.</summary>
        public const float AlignedOffsetM = 0.5f;

        /// <summary>Yaw tolerance, degrees.</summary>
        public const float AlignedYawDeg = 0.5f;

        /// <summary>Beyond this yaw error (exclusive) the subject faces away from the partner.</summary>
        public const float FacingAwayDeg = 90f;

        /// <summary>What the readout shows for one measurement (see engine notes, Readout class). The values are SkiLiftTooltipSystem's row layouts.</summary>
        public enum Readout
        {
            Numbers = 0,
            Straight = 1,
            FacingAway = 2,
            PartnerFacingAway = 3,
        }

        /// <summary>Where the readout rows go (see engine notes, Readout place).</summary>
        public enum ReadoutPlace
        {
            None = 0,
            Mouse = 1,
            World = 2,
        }

        /// <summary><paramref name="subjectIsPreview"/> = the object tool's preview (subject (i)). <paramref name="subjectJustMoved"/> =
        /// subject (ii), a station moved within SkiStationAlignSystem.MovedWindowS. <paramref name="defaultToolActive"/> =
        /// ToolSystem.activeTool is the DefaultToolSystem.</summary>
        public static ReadoutPlace PlaceOf(bool subjectIsPreview, bool subjectJustMoved, bool defaultToolActive)
        {
            if (subjectIsPreview)
                return ReadoutPlace.Mouse;
            if (defaultToolActive)
                return ReadoutPlace.World;
            return subjectJustMoved ? ReadoutPlace.Mouse : ReadoutPlace.None;
        }

        public struct Result
        {
            /// <summary>False when either axis is degenerate (a station rotated so that its -Z has no horizontal component). Yaw-only
            /// placement does not reach this case, but the code guards it anyway.</summary>
            public bool Valid;
            /// <summary>Signed: + left, − right of the partner's axis (seen from the partner).</summary>
            public float LateralM;
            /// <summary>Distance along the partner's axis. ≤ 0 = behind the partner's stub.</summary>
            public float AlongM;
            /// <summary>Signed angle from −f_p to f_s, degrees in (−180, 180]. + counter-clockwise.</summary>
            public float YawDeg;
            /// <summary>Horizontal tip-to-tip distance, meters.</summary>
            public float DistanceM;
            /// <summary>Subject tip height minus partner tip height, meters.</summary>
            public float RiseM;
            /// <summary>atan2(|lateral|, along) in degrees, [0, 180].</summary>
            public float BearingErrorDeg;
            /// <summary>|lateral| ≤ 0.5 m ∧ |yaw| ≤ 0.5° ∧ along > 0.</summary>
            public bool Aligned;
        }

        /// <summary>World position of the HV stub tip: position + mul(rotation, (0,0,-12)), the fixed-grip stations' value. A caller that
        /// has the station's StationDef passes its StubTipLocalZ to the 3-argument overload.</summary>
        public static float3 StubTip(float3 position, quaternion rotation)
        {
            return StubTip(position, rotation, StubTipLocalZ);
        }

        /// <summary>The HV stub tip of a station whose stub ends at <paramref name="stubTipLocalZ"/> (StationDef.StubTipLocalZ, per row:
        /// -12 on the fixed-grip and tram stations, -16 on the detachable and gondola stations). Formula: position + mul(rotation, (0, 0,
        /// stubTipLocalZ)). A non-finite z falls back to StubTipLocalZ (the fixed-grip value).</summary>
        public static float3 StubTip(float3 position, quaternion rotation, float stubTipLocalZ)
        {
            return StubTip(position, rotation, stubTipLocalZ, 0f);
        }

        /// <summary>The same with the lift line axis at prefab-local x <paramref name="stubTipLocalX"/> (StationDef.StubTipLocalX: +4.00
        /// on the tram base, whose 6 x 3 lot moved its building 4 m off the origin. 0 elsewhere). Formula: position + mul(rotation, (x, 0, z)).
        /// A non-finite x counts as 0. A non-finite z falls back to StubTipLocalZ.</summary>
        public static float3 StubTip(float3 position, quaternion rotation, float stubTipLocalZ, float stubTipLocalX)
        {
            float z = float.IsNaN(stubTipLocalZ) || float.IsInfinity(stubTipLocalZ) ? StubTipLocalZ : stubTipLocalZ;
            float x = float.IsNaN(stubTipLocalX) || float.IsInfinity(stubTipLocalX) ? 0f : stubTipLocalX;
            return position + math.mul(rotation, new float3(x, 0f, z));
        }

        /// <summary>The up lane of a loop is the cable on the RIGHT looking uphill. Therefore a carrier that faces its travel direction,
        /// with its hanger at local +x, keeps the hanger OUTBOARD of the tower decks on both sides.
        /// Input: the two chains' midpoints (the mean of a chain's two end points, independent of the chain's direction).
        /// True when the SECOND chain lies right of the first, i.e. the caller must swap them to make chain A the up lane.
        /// False when the first is already right, or when the two cannot be told apart (a degenerate axis, or both midpoints on the same
        /// side within 1 mm: keep the order found).</summary>
        public static bool UpLaneIsSecond(float2 baseXz, float2 topXz, float2 firstMidXz, float2 secondMidXz)
        {
            float2 d = topXz - baseXz;
            float len = math.length(d);
            if (!(len > 1e-3f))
                return false;
            float2 right = new float2(d.y, -d.x) / len;
            float delta = math.dot(secondMidXz - firstMidXz, right);
            return delta > 1e-3f;
        }

        /// <summary>Unit horizontal direction in which the line leaves the station (local −Z), as
        /// (x, z). It returns (0, 0) when degenerate.</summary>
        public static float2 Axis(quaternion rotation)
        {
            float3 f = math.mul(rotation, new float3(0f, 0f, -1f));
            float2 xz = new float2(f.x, f.z);
            float len = math.length(xz);
            return len > 1e-6f ? xz / len : float2.zero;
        }

        public static float Cross(float2 a, float2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        /// <summary>Signed angle from <paramref name="from"/> to <paramref name="to"/>, degrees in
        /// (−180, 180]. + = counter-clockwise seen from above. Both must be non-zero.</summary>
        public static float SignedAngleDeg(float2 from, float2 to)
        {
            float a = math.degrees(math.atan2(Cross(from, to), math.dot(from, to)));
            return a <= -180f ? a + 360f : a;
        }

        public static bool IsAligned(float lateralM, float yawDeg, float alongM)
        {
            return alongM > 0f && math.abs(lateralM) <= AlignedOffsetM && math.abs(yawDeg) <= AlignedYawDeg;
        }

        /// <summary>|yaw| &gt; 90 deg (exclusive, and NaN gives false): the subject's stub points away from the partner rather than back at
        /// it. Yaw only: the caller decides the AlongM &lt;= 0 case first (Classify).</summary>
        public static bool FacesAway(float yawDeg)
        {
            return math.abs(yawDeg) > FacingAwayDeg;
        }

        /// <summary>For a subject behind its partner's stub (Readout.PartnerFacingAway): turning only the partner would leave the subject
        /// facing away, so both stations stand the wrong way round. Turning the partner by 180 deg turns the yaw by 180 deg, and the subject
        /// then faces away when that yaw is beyond FacingAwayDeg.</summary>
        public static bool BothFaceAway(in Result r)
        {
            return Classify(r) == Readout.PartnerFacingAway && math.abs(r.YawDeg) < 180f - FacingAwayDeg;
        }

        /// <summary>The guide is drawn red: one of the two stations faces away, so no line can join them.</summary>
        public static bool WrongWay(Readout cls)
        {
            return cls == Readout.FacingAway || cls == Readout.PartnerFacingAway;
        }

        /// <summary>A free station that faces away from the subject is the partner only when none stands the right way round. The nearest one
        /// wins, and the one shown last frame keeps its place until another is nearer by this many meters.</summary>
        public const float AwaySwitchM = 25f;

        /// <summary>The distance to compare for a candidate that faces away (smaller wins).</summary>
        public static float AwayRank(float distanceM, bool isCurrent)
        {
            return isCurrent ? distanceM - AwaySwitchM : distanceM;
        }

        /// <summary>Two stations whose stub tips are nearer than this never make a lift, meters (the shortest T-bar has 80 m).</summary>
        public const float MinPairM = 40f;
        /// <summary>A pair that stands the wrong way round and nearer than this is two lifts that meet (a base station behind another lift's top
        /// station, front to front: 64 m between the tips of two gondolas), not one lift with a turned station, meters.</summary>
        public const float StackedM = 150f;
        /// <summary>A top station may stand this much lower than its base station (a flat lift on uneven ground), meters.</summary>
        public const float TopLowerTolM = 2f;

        /// <summary>The height from the base station's stub tip up to the top station's, meters.</summary>
        public static float LiftRise(in Result r, bool subjectIsBase) => subjectIsBase ? -r.RiseM : r.RiseM;

        /// <summary>The two stations can be the two ends of one lift: not too near, the top station not below the base station, and not two
        /// lifts that meet. A pair farther apart with a turned station can be: the guide then says which one to turn.</summary>
        public static bool CanPair(in Result r, bool subjectIsBase)
        {
            if (!r.Valid || r.DistanceM < MinPairM || LiftRise(r, subjectIsBase) < -TopLowerTolM)
                return false;
            return r.DistanceM >= StackedM || !WrongWay(Classify(r));
        }

        /// <summary>The partner lies ahead of the subject, on the side where its line leaves.</summary>
        public static bool PartnerAhead(in Result r)
        {
            float yaw = math.radians(r.YawDeg);
            return r.AlongM * math.cos(yaw) + r.LateralM * math.sin(yaw) > 0f;
        }

        /// <summary>The partner among the free stations (CanPair) of the other kind. The best is ahead of the subject before behind it, then has
        /// the smallest bearing error, then is the nearest. A candidate that faces away counts only while no other is there. The callers go
        /// through the stations by index, -1 = none.</summary>
        public struct PartnerPick
        {
            public int Best, Current, Away;
            public float BestErr, CurrentErr;
            private float m_BestDist, m_AwayRank;

            public static PartnerPick Start() => new PartnerPick
            {
                Best = -1, Current = -1, Away = -1, BestErr = float.MaxValue, CurrentErr = float.MaxValue, m_BestDist = float.MaxValue,
                m_AwayRank = float.MaxValue,
            };

            /// <summary><paramref name="isCurrent"/>: the partner shown last frame.</summary>
            public void Offer(int index, in Result r, bool isCurrent)
            {
                if (!(r.AlongM > 0f))
                {
                    float rank = AwayRank(r.DistanceM, isCurrent);
                    if (r.Valid && rank < m_AwayRank)
                    {
                        Away = index;
                        m_AwayRank = rank;
                    }
                    return;
                }
                float err = r.BearingErrorDeg + (PartnerAhead(r) ? 0f : 180f);
                if (isCurrent)
                {
                    Current = index;
                    CurrentErr = err;
                }
                if (err < BestErr || (err == BestErr && r.DistanceM < m_BestDist))
                {
                    Best = index;
                    BestErr = err;
                    m_BestDist = r.DistanceM;
                }
            }
        }

        /// <summary>The direction marks of a station: ChevronCount chevrons in a row along its line direction, fading out.</summary>
        public const int ChevronCount = 4;
        public const float ChevronFirstM = 14f, ChevronStepM = 12f, ChevronHalfWidthM = 6.5f, ChevronDepthM = 6f;

        /// <summary>Chevron <paramref name="i"/> from the stub tip, as one cubic curve (a, b, c, d) whose middle is the point that shows the
        /// direction. <paramref name="axis"/> is a unit direction. One curve, not two lines: translucent lines would show a blotch where they meet.</summary>
        public static void Chevron(float2 tipXz, float2 axis, int i, out float2 a, out float2 b, out float2 c, out float2 d)
        {
            float2 side = new float2(-axis.y, axis.x) * ChevronHalfWidthM;
            float2 back = tipXz + axis * (ChevronFirstM + ChevronStepM * i - ChevronDepthM);
            float2 control = back + axis * (ChevronDepthM / 0.75f);   // a cubic's middle takes 3/4 of its control points
            a = back + side;
            b = control + side * 0.12f;
            c = control - side * 0.12f;
            d = back - side;
        }

        /// <summary>The opacity of chevron <paramref name="i"/>, as a share of the color's own: 1 at the station, then less.</summary>
        public static float ChevronFade(int i) => 1f - 0.22f * i;

        /// <summary>The line tool's check: the other end of the line lies behind this station's stub, so the line would run back through
        /// the building. False for a degenerate axis.</summary>
        public static bool LineLeavesBackward(float2 stationAxis, float2 stubTipXz, float2 otherEndXz)
        {
            return math.lengthsq(stationAxis) > 0.25f && math.dot(stationAxis, otherEndXz - stubTipXz) <= 0f;
        }

        /// <summary>Length of every station's HV stub (the SkiLiftMarker sub-net), meters: it runs from its inner node at local z
        /// StubTipLocalZ + 3 to the tip at StubTipLocalZ, at x StubTipLocalX (all 8 station prefabs: FG / tram -9 to -12, DQ / gondola
        /// -13 to -16. LiftBatch EI-48 checks the mirror).</summary>
        public const float StubLengthM = 3f;

        /// <summary>World position of the HV stub's INNER node (StubTipLocalZ + StubLengthM, toward the building). The vanilla snap
        /// can put either stub node on a net node (a reversed tram base had its inner node merged
        /// onto the line end).</summary>
        public static float3 StubInner(float3 position, quaternion rotation, float stubTipLocalZ, float stubTipLocalX)
        {
            float z = float.IsNaN(stubTipLocalZ) || float.IsInfinity(stubTipLocalZ) ? StubTipLocalZ : stubTipLocalZ;
            return StubTip(position, rotation, z + StubLengthM, stubTipLocalX);
        }

        /// <summary>A station preview's stub node this close (xz) to a built lift line's end node sits on it (vanilla merges the node
        /// there or stands its own node at the same spot). See StationFacingRefusalSystem.</summary>
        public const float AttachTolM = 1f;

        /// <summary>Which of the station's two stub nodes a net node sits on (StationFacingRefusalSystem).</summary>
        public enum StubNode
        {
            None = 0,
            Tip = 1,
            Inner = 2,
        }

        /// <summary>The stub node within AttachTolM (xz) of <paramref name="nodeXz"/>, the nearer one when both are. It returns None when
        /// neither is, or when a position is not finite.</summary>
        public static StubNode StubNodeOn(float2 stubTipXz, float2 stubInnerXz, float2 nodeXz)
        {
            float dTip = math.distance(stubTipXz, nodeXz), dInner = math.distance(stubInnerXz, nodeXz);
            bool tip = dTip <= AttachTolM, inner = dInner <= AttachTolM;   // NaN compares false
            if (tip && (!inner || dTip <= dInner))
                return StubNode.Tip;
            return inner ? StubNode.Inner : StubNode.None;
        }

        /// <summary>One of the station's stub nodes sits on one of these line ends (xz), or its tip reaches one (StationJoinRules.Reaches). A
        /// preview can touch an end without joining it: a station that is being moved touches the end it leaves behind, at any distance.</summary>
        internal static bool JoinsEnd(float2 stubTipXz, float2 stubInnerXz, List<float2> endsXz)
        {
            float2 axis = math.normalize(stubTipXz - stubInnerXz);   // NaN for a stub without a length: reaches nothing
            foreach (float2 end in endsXz)
                if (StubNodeOn(stubTipXz, stubInnerXz, end) != StubNode.None || StationJoinRules.Reaches(stubTipXz, axis, end))
                    return true;
            return false;
        }

        /// <summary>A station preview snapped onto the END node of a built lift line (<paramref name="endXz"/>, under
        /// either of its stub nodes) while the line's next node (<paramref name="nextXz"/>) lies behind the stub, measured from the end
        /// node (LineLeavesBackward). The line would run back through the building.
        /// Returns the stub node that sits on the end. Returns None when the station does not attach there or the line leaves ahead of
        /// the stub.
        /// The vanilla object tool offers the snap with the tool's own rotation as well as the aligned one. Either stub node can land on
        /// the node (the field reversed tram base had its INNER node merged onto the end and placed. Vanilla already refuses the
        /// tip-on-node snap as "Invalid shape"). So a reversed station snaps on, and StationFacingRefusalSystem refuses it.
        /// The caller passes true ends only (LineEnds: one lift-line edge at the node), so it never judges a station on an interior
        /// tower node here.</summary>
        public static StubNode AttachesBackward(float2 stationAxis, float2 stubTipXz, float2 stubInnerXz, float2 endXz, float2 nextXz)
        {
            StubNode on = StubNodeOn(stubTipXz, stubInnerXz, endXz);
            return on != StubNode.None && LineLeavesBackward(stationAxis, endXz, nextXz) ? on : StubNode.None;
        }

        /// <summary>The true ends of a lift-line net: every node with exactly one edge among <paramref name="edges"/> (start, end
        /// pairs), mapped to the other node of that edge (the line's next node). An interior tower node (two edges) is not an end. A
        /// degenerate edge (both nodes the same) is skipped.</summary>
        public static Dictionary<TNode, TNode> LineEnds<TNode>(IEnumerable<KeyValuePair<TNode, TNode>> edges) where TNode : IEquatable<TNode>
        {
            var ends = new Dictionary<TNode, TNode>();
            LineEnds(edges, new Dictionary<TNode, int>(), new Dictionary<TNode, TNode>(), ends);
            return ends;
        }

        /// <summary>LineEnds into caller-owned dictionaries (cleared first. The per-frame caller reuses them).</summary>
        public static void LineEnds<TNode>(IEnumerable<KeyValuePair<TNode, TNode>> edges, Dictionary<TNode, int> degree,
                                           Dictionary<TNode, TNode> next, Dictionary<TNode, TNode> ends) where TNode : IEquatable<TNode>
        {
            degree.Clear();
            next.Clear();
            ends.Clear();
            foreach (KeyValuePair<TNode, TNode> e in edges)
            {
                if (e.Key.Equals(e.Value))
                    continue;
                degree[e.Key] = degree.TryGetValue(e.Key, out int a) ? a + 1 : 1;
                degree[e.Value] = degree.TryGetValue(e.Value, out int b) ? b + 1 : 1;
                next[e.Key] = e.Value;
                next[e.Value] = e.Key;
            }
            foreach (KeyValuePair<TNode, int> d in degree)
                if (d.Value == 1)
                    ends.Add(d.Key, next[d.Key]);
        }

        /// <summary>The readout class of one measurement (first match wins: Straight, PartnerFacingAway, FacingAway, Numbers). An invalid
        /// measurement (a degenerate axis) shows the numbers.</summary>
        public static Readout Classify(in Result r)
        {
            if (r.Aligned)
                return Readout.Straight;
            if (!r.Valid)
                return Readout.Numbers;
            if (r.AlongM <= 0f)
                return Readout.PartnerFacingAway;
            return FacesAway(r.YawDeg) ? Readout.FacingAway : Readout.Numbers;
        }

        /// <summary>The two stations of a planned lift, posed so that they face each other on one axis (LiftPose). Positions carry y NaN:
        /// the station placer sets each building's y by the queue's height rule (StationY, StationPlaceToolSystem.ResolveY).</summary>
        public struct LiftPose
        {
            /// <summary>False when a spot is not finite or the spots are too close for the two stubs (SpotDistanceM at or under
            /// MinTipGapM + both stub offsets).</summary>
            public bool Valid;
            public float3 BasePosition, TopPosition;
            public quaternion BaseRotation, TopRotation;
            /// <summary>Unit horizontal direction from the bottom spot to the top spot, (x, z).</summary>
            public float2 Dir;
            public float SpotDistanceM;
            /// <summary>Horizontal distance between the two stub tips: SpotDistanceM minus both |StubTipLocalZ|.</summary>
            public float TipDistanceM;
            /// <summary>The stub tips (y NaN), for the log and the tests.</summary>
            public float3 BaseTip, TopTip;
        }

        /// <summary>LiftPose refuses spots whose stub tips would end closer than this, meters.</summary>
        public const float MinTipGapM = 1f;

        /// <summary>The planner's lift as two station poses. The spots are the station spots of the plan (PlanLift.Bottom / Top, the lot
        /// centers the overlay draws). Each station's line axis (local x = StubTipLocalX) runs through its spot. So the chord between
        /// the spots is the line, and the tram base's 4 m side offset moves its origin, never the line. The base faces the top: its local
        /// -Z = Dir. The top faces the base: its local -Z = -Dir. Then the stub tips lie on the chord, |StubTipLocalZ| in from each spot.
        /// Yaw convention as quaternion.RotateY: local +z = (sin a, cos a), so local -Z = Dir needs a = atan2(-Dir.x, -Dir.y).</summary>
        public static LiftPose PoseLift(float2 bottomXz, float2 topXz, float baseStubZ, float baseStubX, float topStubZ, float topStubX)
        {
            var p = new LiftPose();
            float bz = math.abs(SkiMath.IsFinite(baseStubZ) ? baseStubZ : StubTipLocalZ), tz = math.abs(SkiMath.IsFinite(topStubZ) ? topStubZ : StubTipLocalZ);
            float bx = SkiMath.IsFinite(baseStubX) ? baseStubX : 0f, tx = SkiMath.IsFinite(topStubX) ? topStubX : 0f;
            float2 d = topXz - bottomXz;
            p.SpotDistanceM = math.length(d);
            if (!math.all(math.isfinite(bottomXz)) || !math.all(math.isfinite(topXz)) || !(p.SpotDistanceM > bz + tz + MinTipGapM))
                return p;
            d /= p.SpotDistanceM;
            p.Dir = d;
            p.BaseRotation = quaternion.RotateY(math.atan2(-d.x, -d.y));
            p.TopRotation = quaternion.RotateY(math.atan2(d.x, d.y));
            float3 b = new float3(bottomXz.x, 0f, bottomXz.y), t = new float3(topXz.x, 0f, topXz.y);
            float3 bo = b - math.mul(p.BaseRotation, new float3(bx, 0f, 0f));
            float3 to = t - math.mul(p.TopRotation, new float3(tx, 0f, 0f));
            float3 btip = StubTip(bo, p.BaseRotation, -bz, bx), ttip = StubTip(to, p.TopRotation, -tz, tx);
            p.BasePosition = new float3(bo.x, float.NaN, bo.z);
            p.TopPosition = new float3(to.x, float.NaN, to.z);
            p.BaseTip = new float3(btip.x, float.NaN, btip.z);
            p.TopTip = new float3(ttip.x, float.NaN, ttip.z);
            p.TipDistanceM = math.distance(btip.xz, ttip.xz);
            p.Valid = true;
            return p;
        }

        /// <summary>PoseLift with the two stations' catalog rows (StubTipLocalZ, StubTipLocalX). An invalid pose when a row is null.</summary>
        public static LiftPose PoseLift(float2 bottomXz, float2 topXz, StationDef baseStation, StationDef topStation)
        {
            if (baseStation == null || topStation == null)
                return new LiftPose { SpotDistanceM = math.distance(bottomXz, topXz) };
            return PoseLift(bottomXz, topXz, baseStation.StubTipLocalZ, baseStation.StubTipLocalX, topStation.StubTipLocalZ, topStation.StubTipLocalX);
        }

        /// <summary>How the station placer sets the y of a station when the caller gives none. VanillaFront is the object tool's height:
        /// the terrain at the lot's front edge (the side away from the line) plus the placement offset (ObjectToolSystem.cs:1608-1625).
        /// On a top station that edge is uphill, so the station floats above the ground at its origin and its stub (5 to 14 m).
        /// LowestOfThree takes the lowest terrain of the front edge, the origin and the line-side edge (the stub tip side). So a pad
        /// station cuts its pad down to that height and never floats (stations cut, never raise the ground).
        /// Fit is the rule per station kind (StationTerrainKind): a pad station takes LowestOfThree, a slope station takes the terrain at
        /// its origin. A slope station does not change the terrain, so LowestOfThree would sink its uphill side (up to about 17 m in the
        /// worst case). The origin height splits the error between the uphill and the downhill side.</summary>
        public enum StationHeightRule : byte { VanillaFront, LowestOfThree, Fit }

        /// <summary>The rule the build queue places its stations with (ResortLiftBuildSystem.DefaultStationHeight). The planner's and
        /// the realizer's tower checks plan with it (LiftLineInput.PlanQueueLine).</summary>
        public const StationHeightRule QueueHeightRule = StationHeightRule.Fit;

        /// <summary>What a station prefab does with the terrain under its lot. Pad: the lot cuts or levels the ground (the fill window or
        /// the cut window is open). Slope: DontRaise and DontLower together, both windows are empty and the terrain does not change
        /// (BuildingUtils.cs:610-617). The placer reads it from the prefab's BuildingTerraformData (TerrainKindOf).</summary>
        public enum StationTerrainKind : byte { Pad, Slope }

        /// <summary>The kind from the prefab's BuildingTerraformData flags: Slope only when both are set.</summary>
        public static StationTerrainKind TerrainKindOf(bool dontRaise, bool dontLower) =>
            dontRaise && dontLower ? StationTerrainKind.Slope : StationTerrainKind.Pad;

        /// <summary>StationY for a pad station (Fit is LowestOfThree then).</summary>
        public static float StationY(StationHeightRule rule, float frontGround, float originGround, float lineSideGround, float placementOffsetY) =>
            StationY(rule, StationTerrainKind.Pad, frontGround, originGround, lineSideGround, placementOffsetY);

        /// <summary>The station's y under <paramref name="rule"/>: the chosen terrain height plus <paramref name="placementOffsetY"/>.
        /// LowestOfThree skips a height that is not finite. Fit on a slope station takes the origin. When the origin is not finite, it
        /// takes the lowest of the other two. NaN when the needed heights are not finite.</summary>
        public static float StationY(StationHeightRule rule, StationTerrainKind kind, float frontGround, float originGround, float lineSideGround,
                                     float placementOffsetY)
        {
            float offset = SkiMath.IsFinite(placementOffsetY) ? placementOffsetY : 0f;
            if (rule == StationHeightRule.VanillaFront)
                return SkiMath.IsFinite(frontGround) ? frontGround + offset : float.NaN;
            if (rule == StationHeightRule.Fit && kind == StationTerrainKind.Slope && SkiMath.IsFinite(originGround))
                return originGround + offset;
            float y = float.PositiveInfinity;
            if (SkiMath.IsFinite(frontGround)) y = math.min(y, frontGround);
            if (SkiMath.IsFinite(originGround)) y = math.min(y, originGround);
            if (SkiMath.IsFinite(lineSideGround)) y = math.min(y, lineSideGround);
            return float.IsPositiveInfinity(y) ? float.NaN : y + offset;
        }

        /// <summary>One station as the build queue places it (PlaceStation): the three terrain heights the placer reads, the station's
        /// y, the stub tip, the stub node's y once the lot has cut its pad, and the rope the line tool reads there.</summary>
        public struct QueueStation
        {
            public StationTerrainKind Kind;
            public float FrontGround, OriginGround, LineSideGround;
            /// <summary>The station's y (StationY under the rule).</summary>
            public float StationY;
            /// <summary>The stub tip (y = NodeY).</summary>
            public float3 Tip;
            /// <summary>The ground under the stub tip after the placement: a pad station cuts it down to StationY, a slope station leaves
            /// the terrain.</summary>
            public float NodeY;
            /// <summary>The station's own rope anchor: StationY + RopeAnchorLocalY (NaN when the row has no anchor).</summary>
            public float RopeY;
        }

        /// <summary>The station kind of a catalog row: Slope when the row keeps the slope (no pad, StationDef.PadBackLocalZ NaN: the FG
        /// top and the tram top), else Pad. In game the placer reads the prefab's BuildingTerraformData (TerrainKindOf); the two agree on
        /// every catalog row (FG tops slope, every other station pad).</summary>
        public static StationTerrainKind CatalogKindOf(StationDef station) =>
            station != null && !SkiMath.IsFinite(station.PadBackLocalZ) ? StationTerrainKind.Slope : StationTerrainKind.Pad;

        /// <summary>A station that levels its approach stands at most this far under the highest ground of its pad, m. On a steeper hill the
        /// ramp up to it is too steep, and the lift tool refuses the line.</summary>
        public const float MaxSinkM = 6f;

        /// <summary>The back edge (prefab-local z, the line side) of the pad that the game draws. The terrain draws a lot out to its smoothing
        /// width past the lot (TBarRules.PadApronM) and stops there, whatever the prefab's offsets say. NaN = the station keeps the slope.</summary>
        internal static float DrawnBackZ(StationDef station) =>
            SkiMath.IsFinite(station.PadBackLocalZ) ? math.max(station.PadBackLocalZ, -station.FrontLocalZ - TBarRules.PadApronM) : float.NaN;

        /// <summary>The height of a station that levels its approach (StationDef.LevelsApproach): a continuous function of the ground there, with
        /// no memory. It only cuts, and the bank behind it grows with the length of its level part. So the station stands high: its level part
        /// goes LevelTopM before the wheel, and as little as LevelTopMinM where the rope would pass too low over the edge of the hill
        /// (RopeSpare), on the steepest hills LevelTopEndM. Where the rope passes too low even there (the edge of a hilltop), the station goes
        /// down until it clears, at most to the lowest ground back to DrawnBackZ and to MaxSinkM under the highest. Between the two heights the
        /// rope never clears, so the way down is short (RopeLowM, SinkOverM). <paramref name="groundAt"/> reads the terrain by local z and x.
        /// NaN when it knows none. A station that fills its pad: BuiltPlane.</summary>
        internal static float LevelPlane(StationDef station, Func<float, float, float> groundAt)
        {
            if (station.FillsPad)
                return BuiltPlane(station, groundAt);
            float level = float.PositiveInfinity, shorter = float.PositiveInfinity, shortest = float.PositiveInfinity;
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity, back = DrawnBackZ(station);
            int n = (int)math.ceil((TBarRules.TopPadFrontM - back) / PadStepM);
            for (int i = 0; i <= n; i++)
            {
                float z = math.max(back, TBarRules.TopPadFrontM - i * PadStepM);
                for (int side = -1; side <= 1; side++)
                {
                    float g = groundAt(z, side * TBarRules.TrackOuterM);
                    if (!SkiMath.IsFinite(g))
                        continue;
                    lo = math.min(lo, g);
                    hi = math.max(hi, g);
                    if (z >= -TBarRules.LevelTopM)
                        level = math.min(level, g);
                }
                if (z < -TBarRules.LevelTopMinM)
                    continue;
                float lanes = 0.5f * (groundAt(z, -TBarRules.HalfGaugeM) + groundAt(z, TBarRules.HalfGaugeM));   // on a tilted hill the lanes count
                if (!SkiMath.IsFinite(lanes))
                    continue;
                shorter = math.min(shorter, lanes);
                if (z >= -TBarRules.LevelTopEndM)
                    shortest = math.min(shortest, lanes);
            }
            if (float.IsPositiveInfinity(lo))
                return float.NaN;
            float lowest = math.max(lo, hi - MaxSinkM);
            if (float.IsPositiveInfinity(level) || float.IsPositiveInfinity(shorter) || float.IsPositiveInfinity(shortest))
                return lowest;
            level = math.max(level, lowest);
            shorter = math.max(shorter, level);
            shortest = math.max(shortest, shorter);
            var left = new float[RopeReads + 1];
            var right = new float[RopeReads + 1];
            for (int i = 0; i <= RopeReads; i++)
            {
                left[i] = groundAt(station.StubTipLocalZ - i, -TBarRules.HalfGaugeM);
                right[i] = groundAt(station.StubTipLocalZ - i, TBarRules.HalfGaugeM);
            }
            float Spare(float plane) => RopeSpare(station, plane, back, left, right);
            // the height between a and b where the spare reaches want: b clears it, a does not
            float Where(float a, float b, float want)
            {
                for (int i = 0; i < 12; i++)
                {
                    float mid = 0.5f * (a + b);
                    if (Spare(mid) >= want)
                        b = mid;
                    else
                        a = mid;
                }
                return b;
            }
            float high = Spare(level) >= RopeSpareM ? level : Spare(shorter) >= RopeSpareM ? Where(level, shorter, RopeSpareM) : shorter;
            float spare = Spare(high);
            if (spare < 0f)
            {
                high = Spare(shortest) >= 0f ? Where(shorter, shortest, 0f) : shortest;
                spare = Spare(high);
            }
            if (spare >= -RopeLowM)
                return high;
            float deep = lowest;
            for (float over = high, plane = high - SinkStepM; plane > lowest; over = plane, plane -= SinkStepM)
                if (Spare(plane) >= 0f)
                {
                    deep = Where(over, plane, 0f);
                    break;
                }
            return math.lerp(high, deep, math.saturate((-RopeLowM - spare) / SinkOverM));
        }

        /// <summary>The height of a station that fills its pad (StationDef.FillsPad), a continuous function of the ground: the ground at its wheel, so
        /// the pad is half cut and half built. On a steep hill it stands higher, as far as the bank in front of it asks (TBarRules.BaseBankM), at most
        /// on the ground under its stub tip. Where the hill falls away behind it, it stands lower, so that guests can walk up the built bank
        /// (TBarRules.MaxFillGrade), at the lowest on the ground at its lot front. NaN when the ground at the wheel is not known.</summary>
        private static float BuiltPlane(StationDef station, Func<float, float, float> groundAt)
        {
            float Lanes(float z) => 0.5f * (groundAt(z, -TBarRules.HalfGaugeM) + groundAt(z, TBarRules.HalfGaugeM));
            float wheel = Lanes(0f), tip = Lanes(station.StubTipLocalZ), bankTop = Lanes(station.StubTipLocalZ - TBarRules.PadApronM);
            float plane = SkiMath.IsFinite(tip) && SkiMath.IsFinite(bankTop) ? math.max(wheel, math.min(tip, bankTop - TBarRules.BaseBankM)) : wheel;
            float front = Lanes(station.FrontLocalZ), foot = Lanes(station.FrontLocalZ + TBarRules.BaseFillEdgeM);
            return SkiMath.IsFinite(front) && SkiMath.IsFinite(foot) ? math.min(plane, math.max(front, foot + TBarRules.MaxFillGrade * TBarRules.BaseFillEdgeM)) : plane;
        }

        /// <summary>The line-side ends of a pad's level part (BuildingTerraformData.m_FlatZ0), pulled back to the edge of its lot.</summary>
        internal static float3 LevelInLot(float3 flatZ0, float lotBackZ) => math.max(flatZ0, lotBackZ);

        /// <summary>The next placement offset of the held station's prefab, from the one it has <paramref name="now"/>. The tool stands the station
        /// at the drawn ground at its lot front (<paramref name="front"/>) plus this offset, and it must stand at <paramref name="plane"/>.
        /// The offset goes half of the way per frame, because it also moves the point the mouse ray hits. Unknown ground changes nothing.</summary>
        internal static float HeldOffset(float vanilla, float plane, float front, float now)
        {
            float want = vanilla + (plane - front);
            return !SkiMath.IsFinite(want) ? now : math.abs(want - now) <= SettledM ? want : math.lerp(now, want, 0.5f);
        }

        /// <summary>The held station's offset is right within this, m.</summary>
        private const float SettledM = 0.02f;

        /// <summary>LevelPlane reads the pad every PadStepM and looks for a deeper place every SinkStepM. It reads the hill under the two lanes
        /// every meter from the stub tip on, RopeReads meters far: past the nearest first tower and the feet behind it.</summary>
        private const float PadStepM = 0.5f, SinkStepM = 0.1f;
        private const int RopeReads = 14;
        /// <summary>The rope gets RopeSpareM over its floor where the hill allows it: a line that keeps its towers while the station moves away
        /// from them hangs lower. A rope up to RopeLowM under its floor keeps the station high, and SinkOverM lower the station is all the way
        /// down. Together they are the planner's own slack at a station (TBarRules.StationSlackM).</summary>
        private const float RopeSpareM = 0.15f, RopeLowM = 0.5f * TBarRules.StationSlackM, SinkOverM = 0.5f * TBarRules.StationSlackM;

        /// <summary>How far the rope from a station on <paramref name="plane"/> to the highest tower at its nearest place stays over the
        /// planner's floor at its lowest point (LiftTowerPlanner.SampleBand), m: the riders' feet are on the ground until they step off, and an
        /// empty bar clears it. <paramref name="left"/> and <paramref name="right"/> = the ground under the two lanes, every meter from the stub
        /// tip on. The station cuts it to its plane back to <paramref name="back"/>. The riders go up on the right.</summary>
        private static float RopeSpare(StationDef station, float plane, float back, float[] left, float[] right)
        {
            float Ground(float[] lane, float z)
            {
                float m = math.clamp(station.StubTipLocalZ - z, 0f, RopeReads);
                int i = math.min((int)m, RopeReads - 1);
                float g = math.lerp(lane[i], lane[i + 1], m - i);
                return z >= back ? math.min(g, plane) : g;
            }
            float tower = station.StubTipLocalZ - TBarRules.FirstTowerM, span = station.RopeAnchorLocalZ - tower, sag4 = 4f * TBarRules.SagRatio * span;
            float from = plane + station.RopeAnchorLocalY, to = 0.5f * (Ground(left, tower) + Ground(right, tower)) + TBarRules.TowerRopeM(TBarRules.Tower48);
            float behind = TBarRules.FeetBehindM(TBarRules.RideReachMinM), spare = float.PositiveInfinity;
            for (float z = station.StubTipLocalZ - TBarRules.RideEndM; z > tower; z -= PadStepM)
            {
                float t = (station.RopeAnchorLocalZ - z) / span, rope = math.lerp(from, to, t) - sag4 * t * (1f - t);
                float floor = math.max(TBarRules.RideRopeY(Ground(right, z - behind), TBarRules.RideReachMinM),
                                       math.max(Ground(left, z), Ground(right, z)) + TBarRules.RestReachM + TBarRules.EmptyClearM);
                float over = rope - floor - TBarRules.WinterLift(station.StubTipLocalZ - z);
                if (!SkiMath.IsFinite(over))
                    return float.NegativeInfinity;   // unknown ground counts as not clear
                spare = math.min(spare, over);
            }
            return spare;
        }

        /// <summary>LevelPlane of a station that stands at <paramref name="origin"/> with <paramref name="rotation"/>.</summary>
        internal static float LevelPlane(StationDef station, float3 origin, quaternion rotation, Func<float3, float> ground)
        {
            float3 o = new float3(origin.x, 0f, origin.z);
            return LevelPlane(station, (z, x) => ground(o + math.mul(rotation, new float3(x, 0f, z))));
        }

        /// <summary>The hill at <paramref name="p"/> without the drawn pad of a T-bar station that stands at <paramref name="stood"/>: the
        /// terrain keeps that pad while the station is being moved. Over the pad and its edge (PadRimM) it is <paramref name="bare"/>, the map's
        /// own ground without any building, so a place has one height wherever the station came from. Elsewhere it is
        /// <paramref name="ground"/>. Without that map (null) the hill runs straight between the ground just outside the two ends of the pad,
        /// and ground under a station that only cuts counts as it is.</summary>
        internal static float BareGround(StationDef station, float3 stood, quaternion stoodRotation, float3 p, Func<float3, float> ground,
                                         Func<float3, float> bare = null)
        {
            float half = OldPadHalfM(station);
            float3 l = math.mul(math.conjugate(stoodRotation), new float3(p.x - stood.x, 0f, p.z - stood.z));
            if (!(math.abs(l.x) < half && math.abs(l.z) < half))
                return ground(p);
            if (bare != null)
                return bare(p);
            float drawn = ground(p);
            if (!station.FillsPad && drawn < stood.y - 0.1f)
                return drawn;
            float3 End(float z) => new float3(stood.x, 0f, stood.z) + math.mul(stoodRotation, new float3(l.x, 0f, z));
            return math.lerp(ground(End(-half)), ground(End(half)), (l.z + half) / (2f * half));
        }

        /// <summary>Half the side of the square that BareGround treats as the old pad, m (the lot is square).</summary>
        internal static float OldPadHalfM(StationDef station) => station.FrontLocalZ + TBarRules.PadApronM + PadRimM;

        /// <summary>The edge of a drawn pad, m: one terrain cell of 3.5 m, across its corners.</summary>
        private const float PadRimM = 5f;

        /// <summary>THE station height rule of the build queue, one pure function for the placer in game (StationPlaceToolSystem.ResolveY)
        /// and for the planner's and the realizer's tower checks (LiftLineInput.PlanQueueLine). The station stands at
        /// <paramref name="origin"/> (xz) with <paramref name="rotation"/>. <paramref name="ground"/> gives the terrain at a world point
        /// (NaN = unknown). It samples the lot front (local z +lotDepthM, BuildingUtils.CalculateFrontPosition), the origin and the line
        /// side (local z -lotDepthM), and takes StationY. The y falls back to the vanilla y, then to the origin. The stub tip is
        /// StubTip(origin, rotation, stubTipLocalZ, stubTipLocalX); a pad station cuts the ground there down to its plane and does not fill
        /// (but <paramref name="fills"/>, StationDef.FillsPad), a slope station leaves it. The line tool reads the station's own rope lane anchor: StationY +
        /// ropeAnchorLocalY (every queue line's end rope = station y + anchor, to 0.01 m). A finite <paramref name="planeY"/> (LevelPlane)
        /// takes the place of the rule.</summary>
        public static QueueStation PlaceStation(StationHeightRule rule, StationTerrainKind kind, float3 origin, quaternion rotation, float lotDepthM,
                                                float stubTipLocalZ, float stubTipLocalX, float ropeAnchorLocalY, float placementOffsetY,
                                                Func<float3, float> ground, float planeY = float.NaN, bool fills = false)
        {
            var s = new QueueStation { Kind = kind };
            float3 o = new float3(origin.x, 0f, origin.z);
            s.OriginGround = ground(o);
            s.FrontGround = s.LineSideGround = s.OriginGround;
            if (SkiMath.IsFinite(lotDepthM))
            {
                s.FrontGround = ground(o + math.mul(rotation, new float3(0f, 0f, lotDepthM)));
                s.LineSideGround = ground(o + math.mul(rotation, new float3(0f, 0f, -lotDepthM)));
            }
            float offset = SkiMath.IsFinite(placementOffsetY) ? placementOffsetY : 0f;
            float y = SkiMath.IsFinite(planeY) && rule != StationHeightRule.VanillaFront ? planeY + offset
                : StationY(rule, kind, s.FrontGround, s.OriginGround, s.LineSideGround, offset);
            if (!SkiMath.IsFinite(y))
            {
                float vanilla = StationY(StationHeightRule.VanillaFront, kind, s.FrontGround, s.OriginGround, s.LineSideGround, offset);
                y = SkiMath.IsFinite(vanilla) ? vanilla : s.OriginGround + offset;
            }
            s.StationY = y;
            float3 tip = StubTip(o, rotation, stubTipLocalZ, stubTipLocalX);
            float g = ground(new float3(tip.x, 0f, tip.z));
            s.NodeY = !SkiMath.IsFinite(g) ? y : kind == StationTerrainKind.Pad && SkiMath.IsFinite(y) ? (fills ? y : math.min(g, y)) : g;
            s.Tip = new float3(tip.x, s.NodeY, tip.z);
            s.RopeY = SkiMath.IsFinite(ropeAnchorLocalY) && SkiMath.IsFinite(y) ? y + ropeAnchorLocalY : float.NaN;
            return s;
        }

        /// <summary>PlaceStation with a catalog row (its lot front FrontLocalZ, stub tip, anchor and kind), placement offset 0 (every lift
        /// station prefab).</summary>
        public static QueueStation PlaceStation(StationHeightRule rule, StationDef station, float3 origin, quaternion rotation,
                                                Func<float3, float> ground) =>
            PlaceStation(rule, CatalogKindOf(station), origin, rotation, station.FrontLocalZ, station.StubTipLocalZ, station.StubTipLocalX,
                station.RopeAnchorLocalY, 0f, ground, station.SetsOwnHeight ? LevelPlane(station, origin, rotation, ground) : float.NaN, station.FillsPad);

        /// <summary>A planned lift as the queue builds it: PoseLift for the two stations, then PlaceStation at each. False (and default
        /// stations) when the pose is invalid or a row is missing.</summary>
        public static bool QueueLift(float2 bottomXz, float2 topXz, StationDef baseStation, StationDef topStation, StationHeightRule rule,
                                     Func<float3, float> ground, out QueueStation bottom, out QueueStation top)
        {
            bottom = top = default;
            LiftPose pose = PoseLift(bottomXz, topXz, baseStation, topStation);
            if (!pose.Valid)
                return false;
            bottom = PlaceStation(rule, baseStation, pose.BasePosition, pose.BaseRotation, ground);
            top = PlaceStation(rule, topStation, pose.TopPosition, pose.TopRotation, ground);
            return true;
        }

        public static Result Measure(float3 partnerTip, float2 partnerAxis, float3 subjectTip, float2 subjectAxis)
        {
            var r = new Result();
            float2 d = new float2(subjectTip.x - partnerTip.x, subjectTip.z - partnerTip.z);
            r.DistanceM = math.length(d);
            r.RiseM = subjectTip.y - partnerTip.y;
            bool partnerOk = math.lengthsq(partnerAxis) > 0.25f;   // unit axis or (0,0) from Axis()
            bool subjectOk = math.lengthsq(subjectAxis) > 0.25f;
            r.Valid = partnerOk && subjectOk;
            if (!partnerOk)
                return r;
            r.LateralM = Cross(partnerAxis, d);
            r.AlongM = math.dot(partnerAxis, d);
            r.BearingErrorDeg = math.degrees(math.atan2(math.abs(r.LateralM), r.AlongM));
            if (subjectOk)
                r.YawDeg = SignedAngleDeg(-partnerAxis, subjectAxis);
            r.Aligned = r.Valid && IsAligned(r.LateralM, r.YawDeg, r.AlongM);
            return r;
        }
    }

    /// <summary>"Moved and settled" episodes, one per station (see engine notes, Move episodes). Fed every update with the census's
    /// last-moved station, its move frame and its wall-clock time.</summary>
    public sealed class StationMoveEpisodes
    {
        /// <summary>A move frame at least this many frames after the station's previous one is a new move.</summary>
        public const int MoveGapFrames = 15;

        /// <summary>Wall-clock seconds without a move before an episode closes (= SkiStationAlignSystem.MovedWindowS).</summary>
        public const double QuietSeconds = 2.0;

        public struct Episode
        {
            public EntityRef Station;
            public int Moves;           // moves separated by ≥ MoveGapFrames frames (≥ 1)
            public int MoveFrames;      // distinct frames on which the station moved
            public long LastFrame;
            public double FirstTime, LastTime;
            public double SpanSeconds => math.max(0.0, LastTime - FirstTime);
        }

        private readonly List<Episode> m_Open = new List<Episode>(4);
        private EntityRef m_SeenStation;
        private long m_SeenFrame = long.MinValue;

        public int OpenCount => m_Open.Count;

        public void Reset()
        {
            m_Open.Clear();
            m_SeenStation = default;
            m_SeenFrame = long.MinValue;
        }

        /// <summary>One observation of the census's last move. The method ignores a null station and a repeat of the last (station, frame)
        /// pair. Otherwise the station's open episode takes the move, or a new episode opens.</summary>
        public void Observe(EntityRef station, long movedFrame, double movedTime)
        {
            if (station.IsNull || (station == m_SeenStation && movedFrame == m_SeenFrame))
                return;
            m_SeenStation = station;
            m_SeenFrame = movedFrame;
            for (int i = 0; i < m_Open.Count; i++)
            {
                Episode ep = m_Open[i];
                if (ep.Station != station)
                    continue;
                if (movedFrame - ep.LastFrame >= MoveGapFrames)
                    ep.Moves++;
                ep.MoveFrames++;
                ep.LastFrame = movedFrame;
                ep.LastTime = movedTime;
                m_Open[i] = ep;
                return;
            }
            m_Open.Add(new Episode
            {
                Station = station,
                Moves = 1,
                MoveFrames = 1,
                LastFrame = movedFrame,
                FirstTime = movedTime,
                LastTime = movedTime,
            });
        }

        /// <summary>Closes ONE open episode that has been quiet for QuietSeconds of wall clock AND MoveGapFrames frames (so a slow frame
        /// rate still waits for the station to settle). Call until it returns false.</summary>
        public bool TryCloseOne(long frameNow, double timeNow, out Episode closed)
        {
            for (int i = 0; i < m_Open.Count; i++)
            {
                Episode ep = m_Open[i];
                if (timeNow - ep.LastTime < QuietSeconds || frameNow - ep.LastFrame < MoveGapFrames)
                    continue;
                m_Open.RemoveAt(i);
                closed = ep;
                return true;
            }
            closed = default;
            return false;
        }
    }
}
