// TBarRules: the T-bar's pure rules: the pose of the hanger, the stick and the riders, the reach that follows the snow, the eases at both
// ends, the limits of a line, the height band of the rope, the tower choice. Pure (Unity.Mathematics only). tests/LiftBatch TB-1 to TB-24.
// Frames: Unity's left-handed world, y up. A bar's local frame is X right, Y up, Z forward (the travel direction).
// A T-bar carrier is a HANGER (clamp, neck and spring box, fixed to the rope) and a STICK (cord, handle and crossbar) that slides in it.
// REACH = the distance from the rope point to the crossbar along the stick. RAKE = the lean of the whole bar, the bottom back.
// ENGAGE b runs from 0 (at rest: plumb, the shortest reach) to 1 (pulling: the full rake, the crossbar CrossbarM over the riders' feet).
// The rake of a pulling bar is fixed, so a rider's seat in the stick's frame is constant. Grade 0.45 = 45 %.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why a T-bar line cannot be built. The names of the locale keys: TBarRules.KeyOf.</summary>
    internal enum TBarRefusal : byte { None = 0, TooShort, TooLong, Grade, Downhill, Tilt, Road, Water, Band, TopEdge, BaseEdge }

    /// <summary>The ground under the riders' track (terrain plus the drawn track), as a struct so a Burst job can use the reach rule.</summary>
    internal interface ITBarGround
    {
        float HeightAt(float2 xz);
    }

    /// <summary>The baked reaches (a NativeArray in the mover job, an array in the tests).</summary>
    internal interface ITBarReach
    {
        float Get(int index);
    }

    /// <summary>The part of a lift loop where riders are pulled. StartS = the loop distance where the loading ease begins, TopM = the meters
    /// from there to the top wheel (0: not known, every bar hangs at rest). First and Count: its baked reaches, one every ReachStepM.</summary>
    internal struct TBarLane
    {
        public double StartS;
        public float TopM;
        public int First, Count;
    }

    internal static class TBarRules
    {
        // ================================================================ the bar (the models' import coordinates)

        /// <summary>The rope point in the hanger mesh and the crossbar's center in the stick mesh.</summary>
        public static readonly float3 GripRope = new float3(0f, 2.58f, 0f), BarPivot = new float3(0f, 0.028f, 0f);
        /// <summary>The reach at rest and the longest the models allow, m.</summary>
        public const float RestReachM = 2.60f, MaxReachM = 4.46f;
        /// <summary>A line is planned this far under the longest reach, m. At the short end the feet may sink this far into the drawn track
        /// (the flat stations: a rope 3.40 m over the ground is 3.30 m over the track, a reach of 2.59 m).</summary>
        public const float ReachMarginM = 0.05f, SinkM = 0.02f;
        /// <summary>The rake of a pulling bar: 15 degrees.</summary>
        public const float RakeRad = 0.26179939f;
        /// <summary>The crossbar's height over the riders' feet, m.</summary>
        public const float CrossbarM = 0.80f;
        /// <summary>The feet stand this far ahead of the crossbar, m. PROPOSAL: the look test sets it.</summary>
        public const float FeetAheadM = 0.18f;
        /// <summary>A rider stands this far to the side of the stick, m.</summary>
        public const float SeatHalfM = 0.30f;
        public const int Seats = 2;
        /// <summary>An empty bar is turned about its stick by at most this, so a row of empty bars does not hang alike: 20 degrees.</summary>
        public const float EmptyYawMaxRad = 0.34906585f;
        /// <summary>The wind swing of an empty bar as a share of a chair's (sideways swing at the towers is not checked yet).</summary>
        public const float SwingShare = 0.25f;

        // ================================================================ the line

        /// <summary>Each lane's distance from the line's axis, the rope height at both stations, the loop's speed.</summary>
        public const float HalfGaugeM = 1.5f, StationRopeM = 3.40f, SpeedMps = 2.5f;
        /// <summary>The load point behind the base wheel's center and the last place to let go before the top wheel's center, m.</summary>
        public const float LoadPointM = 1.20f, LetGoM = 4.5f;
        /// <summary>The riders step off from here to LetGoM before the top wheel's center, m.</summary>
        public const float UnloadFromM = 9.0f;
        /// <summary>The same place, measured from the top station's stub tip, m.</summary>
        public const float RideEndM = 1.0f;
        /// <summary>The loading ease begins this far before the load point and is this long, m.</summary>
        public const float LoadEaseFromM = 4.0f, EaseM = 2.5f;
        /// <summary>The board window ends this far after the load point, m (SkiLiftDayRules: -1.0 to +6.0). An empty bar goes to rest after it.</summary>
        public const float BoardUntilM = 6.0f;
        /// <summary>After the riders step off, the bar goes to rest in this many seconds of lift time.</summary>
        public const float ReleaseS = 1.0f;

        // ================================================================ the limits of a line

        /// <summary>The steepest grade up over GradeWindowM and down over ShortWindowM, and the most tilt across the track over ShortWindowM.</summary>
        public const float MaxGrade = 0.45f, MaxDownGrade = 0.05f, MaxTilt = 0.15f;
        public const float GradeWindowM = 20f, ShortWindowM = 10f;
        /// <summary>The length of a line, m. LineRefusal checks the plan view. The lift tool keeps a new line to the longest length along the slope
        /// (LiftLengthRules).</summary>
        public const float MinLengthM = 80f, MaxLengthM = 1200f;
        /// <summary>Water deeper than this under the track refuses the line, m.</summary>
        public const float MaxWaterM = 0.1f;
        /// <summary>Tower spans, m, and the sag at mid-span as a share of the span (0.4 m at 40 m), growing with the span.</summary>
        public const float SpanMinM = 10f, SpanTypicalM = 40f, SpanMaxM = 50f, SagRatio = 0.01f;
        /// <summary>The first tower's distance from a station's stub tip, m: never nearer than the first (the game joins a span that ends
        /// within 11 m of the tip), and no farther than the second where the planner can choose.</summary>
        public const float FirstTowerM = 12f, FirstTowerMaxM = 20f;
        /// <summary>The planner lets a station stand this much too low before it refuses the ground there, m. The rope on the last FirstTowerM before
        /// the top may hang this much too low as well.</summary>
        public const float StationSlackM = 0.10f;
        /// <summary>The top station's level part, m: LevelTopM before its wheel, LevelTopMinM on a steep hill, LevelTopEndM where the rope needs
        /// even that (the riders have let go by then), TopPadFrontM behind the wheel. The last one is the end of the prefab's cut window
        /// (tools/r341/surgery.js), a short one keeps the bank low.</summary>
        public const float LevelTopM = 7f, LevelTopMinM = 4.5f, LevelTopEndM = 3f, TopPadFrontM = 5.5f;
        /// <summary>Ground that rises more than this counts as not level.</summary>
        public const float LevelGrade = 0.05f;
        /// <summary>The station at the bottom cuts its ground level this far in front of its stub tip, soft edge included, m. The bank at the end
        /// of the cut is steeper than the hill.</summary>
        public const float BaseCutM = 20f;
        /// <summary>The bank in front of the bottom station rises at most this much, m: the station stands that high (StationAlign.LevelPlane).
        /// A higher bank ends in an edge that the rope cannot pass from the hollow at its foot.</summary>
        public const float BaseBankM = 3.5f;
        /// <summary>The built bank behind the bottom station is at most this steep on average: guests on foot come up there (BootWalkRules.MaxGrade).</summary>
        public const float MaxFillGrade = 0.8f;
        /// <summary>The most a rope may bend at a tower, degrees, up or down. The chairs' rule is 4 degrees a wheel, which gives 8 for the two
        /// wheels every T-bar tower has. But the bars fix the rope's height over the ground, so at the station's last tower the rope bends as
        /// much as the hill does (45 % = 24 degrees, and the rope's own rise beside the station). No model has more wheels and no player can
        /// change the hill there: the refusals judge the ground, and a line that passes them shows no tower warning.</summary>
        public const float BendCapDeg = 40f;
        /// <summary>The empty bar keeps this over the snow in a span, m.</summary>
        public const float EmptyClearM = 0.50f;
        /// <summary>A built line stands as it is, and its spans do not read as low, while it is at most this much under its floor, m.</summary>
        public const float KeepTolM = 0.10f;
        /// <summary>A bridge whose deck is this far over the ground clears the tallest tower and the rope, m: it is no road on the track.</summary>
        public const float BridgeClearM = 7f;
        /// <summary>The most the rope may bend up at a tower with hold-down wheels: 8 degrees (two wheels).</summary>
        public const float HoldMaxRad = 0.13962634f;
        /// <summary>A tower whose rope bends up by more than this needs the hold-down head (0.25 degrees: rounding of a straight rope).</summary>
        public const float HoldFromRad = 0.0043633231f;

        // ================================================================ the drawn track

        /// <summary>The track's edges from the line's axis, m (the up lane only), and its lift over the ground at the edge and in the middle.</summary>
        public const float TrackInnerM = 0.55f, TrackOuterM = 2.65f, TrackEdgeLiftM = 0.05f, TrackMidLiftM = 0.10f;

        /// <summary>The track's lift over the ground at <paramref name="outM"/> from the line's axis (0 beside the track).</summary>
        public static float TrackLift(float outM)
        {
            if (outM < TrackInnerM || outM > TrackOuterM)
                return 0f;
            float mid = 0.5f * (TrackInnerM + TrackOuterM), half = 0.5f * (TrackOuterM - TrackInnerM);
            return math.lerp(TrackMidLiftM, TrackEdgeLiftM, Smooth(math.abs(outM - mid) / half));
        }

        /// <summary>The most that snow raises the surface under the skis over TrackMidLiftM, m. Snow depth is no height in the game: the drawn
        /// snow of a trail rises 0.12 m per meter of depth and stops at this (TrailRibbonRules.MaxDepthLiftM, reached at 1.25 m).</summary>
        public const float WinterLiftM = 0.15f, WinterLiftFromM = 15f;

        /// <summary>The lift the planner counts at <paramref name="stationM"/> meters from the nearer station: none at the station (the
        /// track lies on its cleared pad), all of it from WinterLiftFromM on.</summary>
        public static float WinterLift(float stationM) => WinterLiftM * math.saturate(stationM / WinterLiftFromM);

        // ================================================================ the eases

        /// <summary>Smoothstep on 0 .. 1.</summary>
        public static float Smooth(float x)
        {
            x = math.saturate(x);
            return x * x * (3f - 2f * x);
        }

        /// <summary>Engage b of a bar on the UP lane. <paramref name="s"/> = its arc on the rope, <paramref name="loadS"/> = the load
        /// point's, <paramref name="sinceRelease"/> = seconds of lift time since its riders stepped off (negative: they did not).
        /// The bar is ready before the riders come (every bar, also an empty one) and stays ready through the board window, so seating
        /// never moves a bar. On the wheels and the down lane b is 0: do not call this there.</summary>
        public static float Engage(float s, float loadS, bool loaded, float sinceRelease = -1f)
        {
            if (sinceRelease >= 0f && !loaded)
                return 1f - Smooth(sinceRelease / ReleaseS);
            float up = Smooth((s - (loadS - LoadEaseFromM)) / EaseM);
            if (loaded)
                return up;
            return up * (1f - Smooth((s - (loadS + BoardUntilM)) / EaseM));
        }

        /// <summary>The riders step off now: a loaded bar at or past the start of the unload window (one found late steps off at once).
        /// <paramref name="topS"/> = the top wheel's center.</summary>
        public static bool UnloadDue(float s, float topS) => s >= topS - UnloadFromM;

        // ================================================================ the reach

        /// <summary>The reach of a pulling bar whose rope point is <paramref name="rope"/>, traveling along <paramref name="dir"/> (level,
        /// length 1): the crossbar is CrossbarM over the ground under the riders' feet. Not clamped: the caller checks ReachError.
        /// Three steps: each shrinks the error by grade x tan(rake), 0.12 at 45 %, so under 3 mm is left.</summary>
        public static float RawReach<TGround>(ref TGround ground, float3 rope, float2 dir, float rake = RakeRad, float ahead = FeetAheadM)
            where TGround : struct, ITBarGround
        {
            math.sincos(rake, out float sin, out float cos);
            float reach = 3.5f;
            for (int i = 0; i < 3; i++)
                reach = (rope.y - CrossbarM - ground.HeightAt(rope.xz - dir * (reach * sin - ahead))) / cos;
            return reach;
        }

        /// <summary>The reach the models can show.</summary>
        public static float ClampReach(float reach) => math.clamp(reach, RestReachM, MaxReachM);

        /// <summary>How far the feet miss the snow with the clamped reach, m along the stick: positive = in the air, negative = in the snow.</summary>
        public static float ReachError(float reach) => reach - ClampReach(reach);

        /// <summary>The reach now: at rest RestReachM, pulling <paramref name="full"/>.</summary>
        public static float ReachNow(float full, float b) => RestReachM + b * (ClampReach(full) - RestReachM);

        // ================================================================ the pose

        internal struct Pose
        {
            public float3 HangerPos, StickPos;
            public quaternion HangerRot, StickRot;
        }

        /// <summary>The bar's pose. <paramref name="yaw"/> = the rope's level heading (a bar does not pitch with the rope),
        /// <paramref name="reach"/> = ReachNow, <paramref name="emptyYaw"/> = EmptyYaw of the bar, <paramref name="swing"/> = PoseOnLane's.
        /// Hanger and stick swing as one about the rope.</summary>
        public static Pose PoseOf(float3 rope, quaternion yaw, float b, float reach, float emptyYaw, float rake = RakeRad, float2 swing = default)
        {
            swing *= SwingShare * (1f - b);
            quaternion r = math.mul(yaw, quaternion.RotateX(rake * b - swing.y));   // positive: the bottom goes back
            if (swing.x != 0f)
                r = math.mul(yaw, math.mul(quaternion.RotateZ(swing.x), quaternion.RotateX(rake * b - swing.y)));
            Pose p;
            p.HangerRot = r;
            p.HangerPos = rope - math.mul(r, GripRope);
            p.StickRot = math.mul(r, quaternion.RotateY(emptyYaw * (1f - b)));
            p.StickPos = rope + math.mul(r, new float3(0f, -reach, 0f)) - math.mul(p.StickRot, BarPivot);
            return p;
        }

        /// <summary>A rider's place in the stick's frame (seat 0 left, 1 right): upright, on the snow, <paramref name="ahead"/> of the crossbar.
        /// Constant for a pulling bar.</summary>
        public static void RiderSeat(int seat, out float3 pos, out quaternion rot, float rake = RakeRad, float ahead = FeetAheadM)
        {
            rot = quaternion.RotateX(-rake);
            pos = BarPivot + math.mul(rot, new float3(seat == 0 ? -SeatHalfM : SeatHalfM, -CrossbarM, ahead));
        }

        /// <summary>The turn of bar <paramref name="index"/> about its stick while it hangs empty: spread over +-EmptyYawMaxRad, the
        /// neighbors never alike (the golden ratio sequence).</summary>
        public static float EmptyYaw(int index) => (2f * math.frac((index & 0xFFFF) * 0.61803399f + 0.5f) - 1f) * EmptyYawMaxRad;

        /// <summary>The soft edge of a station's level ground, m (LiftLineInput.PadApronM), also the farthest the game draws a pad past its lot.
        /// MaxRampGrade = how steep the last meters up to the top station's pad may be.</summary>
        public const float PadApronM = 8f, MaxRampGrade = 0.55f;
        /// <summary>The soft edges of the bottom station's pad, m, as the game draws them: cut ground rises to the hill over the first, filled ground
        /// goes down to it over the second. Heights read in the game fit this within 0.05 m on average.</summary>
        public const float BaseCutEdgeM = 6.5f, BaseFillEdgeM = 7f;
        /// <summary>The terrain has one height per cell of this size, m, and runs straight between the centers of the cells.</summary>
        public const float TerrainCellM = 3.5f;

        // ================================================================ a bar on its loop

        /// <summary>The distance between two baked reaches, m, and the reach before the first bake: a rope 4.40 m over flat ground.</summary>
        public const float ReachStepM = 0.5f, FlatReachM = 3.62f;

        /// <summary>The raw reach <paramref name="u"/> meters along the lane, between the two nearest baked ones.</summary>
        public static float ReachAt<TReach>(ref TReach reach, in TBarLane lane, float u) where TReach : struct, ITBarReach
        {
            if (lane.Count <= 0)
                return FlatReachM;
            float at = math.clamp(u / ReachStepM, 0f, lane.Count - 1);
            int i = math.min((int)at, lane.Count - 1), j = math.min(i + 1, lane.Count - 1);
            return math.lerp(reach.Get(lane.First + i), reach.Get(lane.First + j), at - i);
        }

        /// <summary>The pose of a bar at loop distance <paramref name="s"/>: pulling where it is loaded or where riders board, at rest on the
        /// wheels, the down lane and the empty way up. <paramref name="swing"/> = a chair's swing here (roll, fore-aft): an empty bar takes
        /// SwingShare of it, a pulling bar none. The option for moving carriers changes the swing only.</summary>
        public static Pose PoseOnLane<TReach>(ref TReach reach, in TBarLane lane, double s, double length, bool loaded, float sinceRelease,
                                              float3 rope, quaternion yaw, float emptyYaw, float2 swing) where TReach : struct, ITBarReach
        {
            double u = s - lane.StartS;
            u -= math.floor(u / length) * length;
            if (!(lane.TopM > 0f) || u >= lane.TopM)
                return PoseOf(rope, yaw, 0f, RestReachM, emptyYaw, RakeRad, swing);
            float b = Engage((float)u, LoadEaseFromM, loaded, sinceRelease);
            return PoseOf(rope, yaw, b, b > 0f ? ReachNow(ReachAt(ref reach, lane, (float)u), b) : RestReachM, emptyYaw, RakeRad, swing);
        }

        // ================================================================ the band of the rope

        /// <summary>The rope's height over the SNOW (the ground plus the drawn track) straight under it, for a reach on an even slope:
        /// RawReach turned around.</summary>
        public static float RopeHeight(float reach, float grade, float rake = RakeRad)
        {
            math.sincos(rake, out float sin, out float cos);
            return CrossbarM + reach * cos - grade * (reach * sin - FeetAheadM);
        }

        /// <summary>The lowest rope over the bare GROUND on this grade: the riders' feet stay on the track (SinkM), and an empty bar keeps
        /// EmptyClearM.</summary>
        public static float RopeMin(float grade) => math.max(RestReachM + EmptyClearM, TrackMidLiftM + RopeHeight(RestReachM - SinkM, grade));

        /// <summary>The highest rope over the bare GROUND on this grade: never over the highest tower.</summary>
        public static float RopeMax(float grade) =>
            math.min(TowerRopeM(Tower48), TrackMidLiftM + RopeHeight(MaxReachM - ReachMarginM, grade));

        /// <summary>The reaches a line may be planned with, m.</summary>
        public const float RideReachMinM = RestReachM - SinkM, RideReachMaxM = MaxReachM - ReachMarginM;

        /// <summary>How far the riders' feet are behind the rope point of a pulling bar, m.</summary>
        public static float FeetBehindM(float reach) => reach * math.sin(RakeRad) - FeetAheadM;

        /// <summary>The rope's height for a pulling bar with this reach whose riders' feet stand over bare ground at
        /// <paramref name="feetGroundY"/> (plus the drawn track): RawReach turned around, on any ground.</summary>
        public static float RideRopeY(float feetGroundY, float reach) => feetGroundY + TrackMidLiftM + CrossbarM + reach * math.cos(RakeRad);

        // ================================================================ the towers

        public const int TowerNone = -1, Tower41 = 0, Tower44 = 1, Tower48 = 2, TowerCount = 3;

        /// <summary>The rope height of a tower model, m.</summary>
        public static float TowerRopeM(int tower) => tower == Tower41 ? 4.10f : tower == Tower44 ? 4.40f : 4.80f;

        /// <summary>The 41 and the 44 also come with wheels over the rope (for a hollow); the 48 does not.</summary>
        public static bool HasHold(int tower) => tower == Tower41 || tower == Tower44;

        /// <summary>The tower for a place whose rope may be between <paramref name="minRopeM"/> and <paramref name="maxRopeM"/> over the ground.
        /// The 44 wherever it fits, else the 48 where the rope must be higher, else the 41. <paramref name="bendUp"/> = the rope's turn up
        /// at the tower, rad (positive in a hollow): over HoldFromRad only a tower with hold-down wheels, over HoldMaxRad none.</summary>
        public static int PickTower(float minRopeM, float maxRopeM, float bendUp = 0f)
        {
            if (bendUp > HoldMaxRad)
                return TowerNone;
            bool hold = bendUp > HoldFromRad;
            if (Fits(Tower44, minRopeM, maxRopeM))
                return Tower44;
            if (!hold && Fits(Tower48, minRopeM, maxRopeM))
                return Tower48;
            return Fits(Tower41, minRopeM, maxRopeM) ? Tower41 : TowerNone;
        }

        private static bool Fits(int tower, float min, float max)
        {
            float h = TowerRopeM(tower);
            return h >= min - 1e-4f && h <= max + 1e-4f;
        }

        /// <summary>The model's name.</summary>
        public static string TowerMesh(int tower, bool hold)
        {
            string size = tower == Tower41 ? "41" : tower == Tower44 ? "44" : "48";
            return "SkiTBarTower" + size + (hold && HasHold(tower) ? "HoldA" : "A");
        }

        /// <summary>The rope's sag at mid-span, m: SagRatio of a typical span, growing with the span's square.</summary>
        public static float SagM(float spanM) => SagRatio * spanM * spanM / SpanTypicalM;

        // ================================================================ the refusals

        /// <summary>The steepest rise over any stretch of <paramref name="windowM"/>, as a grade (negative: down everywhere). The heights
        /// are <paramref name="stepM"/> apart; a line shorter than the window is measured from end to end. <paramref name="from"/> = the
        /// first height that counts, <paramref name="to"/> = the last one.</summary>
        public static float MaxGradeUp(float[] h, float stepM, float windowM, int from = 0, int to = int.MaxValue) => Extreme(h, stepM, windowM, 1f, from, to);

        /// <summary>The steepest fall over any stretch of <paramref name="windowM"/>, as a positive grade.</summary>
        public static float MaxGradeDown(float[] h, float stepM, float windowM) => Extreme(h, stepM, windowM, -1f);

        private static float Extreme(float[] h, float stepM, float windowM, float sign, int from = 0, int to = int.MaxValue)
        {
            int last = h == null ? -1 : math.min(to, h.Length - 1);
            if (last - from < 1)
                return 0f;
            int n = math.clamp((int)math.round(windowM / stepM), 1, last - from);
            float worst = float.MinValue;
            for (int i = from; i + n <= last; i++)
                worst = math.max(worst, sign * (h[i + n] - h[i]) / (n * stepM));
            return worst;
        }

        /// <summary>The most tilt across the track, averaged over any stretch of ShortWindowM. The two rows are the ground at the track's
        /// edges, <paramref name="acrossM"/> apart.</summary>
        public static float MaxTiltOf(float[] left, float[] right, float acrossM, float stepM)
        {
            int count = left == null || right == null ? 0 : math.min(left.Length, right.Length);
            if (count == 0)
                return 0f;
            int n = math.clamp((int)math.round(ShortWindowM / stepM) + 1, 1, count);
            float sum = 0f, worst = 0f;
            for (int i = 0; i < count; i++)
            {
                sum += left[i] - right[i];
                if (i >= n)
                    sum -= left[i - n] - right[i - n];
                if (i >= n - 1)
                    worst = math.max(worst, math.abs(sum) / (n * acrossM));
            }
            return worst;
        }

        /// <summary>A stretch of road stands in the riders' way: it lies lower than BridgeClearM over the ground at one of its ends.</summary>
        public static bool RoadOnTrack(float deckA, float groundA, float deckB, float groundB) =>
            math.min(deckA - groundA, deckB - groundB) < BridgeClearM;

        /// <summary>The first reason that this line cannot be a T-bar, before any tower is planned. <paramref name="mid"/> = the ground along
        /// the up lane from the base to the top, <paramref name="left"/> and <paramref name="right"/> at the track's edges.
        /// <paramref name="road"/>: a road, track or path crosses the track. <paramref name="waterM"/> = the deepest water under it.</summary>
        public static TBarRefusal LineRefusal(float lengthM, float[] mid, float[] left, float[] right, float stepM, bool road, float waterM)
        {
            if (lengthM < MinLengthM)
                return TBarRefusal.TooShort;
            if (lengthM > MaxLengthM)
                return TBarRefusal.TooLong;
            const float eps = 1e-4f;
            if (MaxGradeUp(mid, stepM, GradeWindowM) > MaxGrade + eps)
                return TBarRefusal.Grade;
            if (MaxGradeDown(mid, stepM, ShortWindowM) > MaxDownGrade + eps)
                return TBarRefusal.Downhill;
            if (MaxTiltOf(left, right, TrackOuterM - TrackInnerM, stepM) > MaxTilt + eps)
                return TBarRefusal.Tilt;
            if (road)
                return TBarRefusal.Road;
            return waterM > MaxWaterM ? TBarRefusal.Water : TBarRefusal.None;
        }

        /// <summary>The refusal of a planned rope: Band when any raw reach along the ride (load point to the unload window) is outside the
        /// models' reach (over the ground plus the track): SinkM too short or less than ReachMarginM left.</summary>
        public static TBarRefusal BandRefusal(float minReachM, float maxReachM) =>
            minReachM < RestReachM - SinkM - 1e-4f || maxReachM > MaxReachM - ReachMarginM + 1e-4f ? TBarRefusal.Band : TBarRefusal.None;

        /// <summary>The refusal's locale key, null for None.</summary>
        public static string KeyOf(TBarRefusal r)
        {
            switch (r)
            {
                case TBarRefusal.TooShort: return "TOO_SHORT";
                case TBarRefusal.TooLong: return "TOO_LONG";
                case TBarRefusal.Grade: return "TBAR_GRADE";
                case TBarRefusal.Downhill: return "TBAR_DOWN";
                case TBarRefusal.Tilt: return "TBAR_TILT";
                case TBarRefusal.Road: return "TBAR_ROAD";
                case TBarRefusal.Water: return "TBAR_WATER";
                case TBarRefusal.Band: return "TBAR_BAND";
                case TBarRefusal.TopEdge: return "TBAR_TOP";
                case TBarRefusal.BaseEdge: return "TBAR_BASE";
                default: return null;
            }
        }
    }
}
