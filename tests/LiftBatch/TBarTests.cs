// The T-bar's pure rules (TBarRules.cs). Where-tags `tbar/...`, TB-1 to TB-42. Pinned:
// - The pose: the crossbar 0.80 m over the feet, the feet on the snow, the rope point in the clamp, the riders upright (TB-1 to TB-4).
// - The eases: no jump, ready before the board window, at rest before the top wheel; the unload window at game speed 8 (TB-5 to TB-9).
// - The band, the station rope and the towers per grade (TB-10 to TB-13). The refusals: both sides, the order, the keys (TB-14 to TB-16).
// - Whole lines on even and wavy slopes keep the feet on the snow under a sagging rope (TB-17), a row of empty bars (TB-18).
// - The lift tool's plan holds the reach on every grade, over a bump and on deep snow (TB-19 to TB-21), and names what it refuses (TB-22).
// - Bends, spans, the kept line, level stations, refusal counts, the bars per line (TB-25 to TB-31). The mover's pose on a loop (TB-32), the track (TB-33),
//   build orders (TB-34), a base's place (TB-35), a move (TB-36, TB-37), the top's height (TB-38), the base's slopes, walk, tool height and plans before and after it stands (TB-39 to TB-42).

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class TBarTests
    {
        private static Func<bool, string, string, bool> s_Check;
        public static readonly List<string> Report = new List<string>();

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Tb1ReachOnGrades();
            Tb2ReachOnRoughGround();
            Tb3PoseJoints();
            Tb4Seat();
            Tb5EaseContinuity();
            Tb6ReadyBeforeBoarding();
            Tb7EmptyAfterWindow();
            Tb8Release();
            Tb9UnloadAtSpeed8();
            Tb10BandTable();
            Tb11BandInverse();
            Tb12StationRope();
            Tb13Towers();
            Tb14GradeAndDown();
            Tb15TiltAndRest();
            Tb16Keys();
            Tb17WholeLines();
            Tb18EmptyRow();
            Tb19PlannedLines();
            Tb20Bump();
            Tb21Snow();
            Tb22Refusals();
            Tb23SameEitherWay();
            Tb24OtherTypes();
            Tb25Bends();
            Tb26Spans();
            Tb27Keep();
            Tb28LevelTop();
            Tb29Counted();
            Tb30BaseOnHill();
            Tb31Pitch();
            Tb32OnTheLoop();
            Tb33Track();
            Tb34BuildOrders();
            Tb35BasePlacement();
            Tb36MovedFromALine();
            Tb37MovedOffItsPad();
            Tb38OneHeightPerPlace();
            Tb39BaseOnEvenSlopes();
            Tb40WalkToTheBase();
            Tb41HeldHeight();
            Tb42PlanStandPlan();
        }

        private static bool Check(bool cond, string where, string msg) => s_Check(cond, "tbar/" + where, msg);

        private static string F(float v) => v.ToString("F4", CultureInfo.InvariantCulture);

        /// <summary>An even slope: up along +Z by the grade.</summary>
        private struct Slope : ITBarGround
        {
            public float Grade;
            public float HeightAt(float2 xz) => 100f + Grade * xz.y;
        }

        /// <summary>A slope with waves (0.3 m high, 14 m long): steeper than any drawn ground between two height samples.</summary>
        private struct Waves : ITBarGround
        {
            public float Grade;
            public float HeightAt(float2 xz) => 100f + Grade * xz.y + 0.3f * math.sin(xz.y * 2f * math.PI / 14f);
        }

        private static readonly float2 s_Up = new float2(0f, 1f);

        /// <summary>The feet of a rider on a pulling bar, in the world, from the pose chain the game uses (stick pose x seat).</summary>
        private static float3 Feet(TBarRules.Pose p, int seat, float rake = TBarRules.RakeRad)
        {
            TBarRules.RiderSeat(seat, out float3 pos, out quaternion _, rake);
            return p.StickPos + math.mul(p.StickRot, pos);
        }

        private static void Tb1ReachOnGrades()
        {
            for (int g = -10; g <= 45; g += 5)
                foreach (float rake in new[] { TBarRules.RakeRad, math.radians(20f) })
                {
                    var ground = new Slope { Grade = g / 100f };
                    float rope = 100f + TBarRules.RopeHeight(3.4f, g / 100f, rake);
                    var p = new float3(0f, rope, 0f);
                    float reach = TBarRules.RawReach(ref ground, p, s_Up, rake);
                    Check(math.abs(reach - 3.4f) < 0.003f, "TB-1", $"grade {g} %: reach {F(reach)}, expected 3.4");
                    TBarRules.Pose pose = TBarRules.PoseOf(p, quaternion.identity, 1f, reach, 0f, rake);
                    for (int seat = 0; seat < TBarRules.Seats; seat++)
                    {
                        float3 feet = Feet(pose, seat, rake);
                        float gap = feet.y - ground.HeightAt(feet.xz);
                        Check(math.abs(gap) < 0.004f, "TB-1", $"grade {g} %, seat {seat}: the feet are {F(gap)} m off the snow");
                    }
                }
        }

        private static void Tb2ReachOnRoughGround()
        {
            float worst = 0f;
            var ground = new Waves { Grade = 0.25f };
            for (float z = 0f; z < 28f; z += 0.25f)
            {
                var p = new float3(0f, 100f + 0.25f * z + 3.9f, z);
                float reach = TBarRules.RawReach(ref ground, p, s_Up);
                TBarRules.Pose pose = TBarRules.PoseOf(p, quaternion.identity, 1f, reach, 0f);
                float3 feet = Feet(pose, 0);
                worst = math.max(worst, math.abs(feet.y - ground.HeightAt(feet.xz)));
            }
            Check(worst < 0.02f, "TB-2", $"waves of 0.3 m: the feet miss the snow by {F(worst)} m");
        }

        private static void Tb3PoseJoints()
        {
            var rope = new float3(12f, 104f, -7f);
            foreach (float yawDeg in new[] { 0f, 77f, 200f })
                for (float b = 0f; b <= 1f; b += 0.125f)
                {
                    quaternion yaw = quaternion.RotateY(math.radians(yawDeg));
                    float reach = TBarRules.ReachNow(4.0f, b);
                    TBarRules.Pose p = TBarRules.PoseOf(rope, yaw, b, reach, 0.3f);
                    float3 clamp = p.HangerPos + math.mul(p.HangerRot, TBarRules.GripRope);
                    float3 bar = p.StickPos + math.mul(p.StickRot, TBarRules.BarPivot);
                    Check(math.distance(clamp, rope) < 1e-4f, "TB-3", $"yaw {yawDeg}, b {b}: the clamp is {F(math.distance(clamp, rope))} m off the rope");
                    Check(math.abs(math.distance(bar, rope) - reach) < 1e-4f, "TB-3", $"yaw {yawDeg}, b {b}: crossbar at {F(math.distance(bar, rope))}, reach {F(reach)}");
                    // the bottom goes BACK: behind the rope point along the travel direction
                    float back = math.dot(rope - bar, math.mul(yaw, new float3(0f, 0f, 1f)));
                    Check(math.abs(back - reach * math.sin(TBarRules.RakeRad * b)) < 1e-3f, "TB-3", $"yaw {yawDeg}, b {b}: the crossbar trails by {F(back)}");
                    // the stick slides along the hanger: both share one axis
                    float3 ha = math.mul(p.HangerRot, math.up()), sa = math.mul(p.StickRot, math.up());
                    Check(math.dot(ha, sa) > 0.99999f, "TB-3", $"yaw {yawDeg}, b {b}: the stick left the hanger's axis");
                }
        }

        private static void Tb4Seat()
        {
            foreach (float yawDeg in new[] { 0f, 131f })
            {
                quaternion yaw = quaternion.RotateY(math.radians(yawDeg));
                TBarRules.Pose p = TBarRules.PoseOf(new float3(0f, 104f, 0f), yaw, 1f, 3.5f, 0.3f);
                float3 bar = p.StickPos + math.mul(p.StickRot, TBarRules.BarPivot);
                float3 fwd = math.mul(yaw, new float3(0f, 0f, 1f)), right = math.mul(yaw, new float3(1f, 0f, 0f));
                for (int seat = 0; seat < 2; seat++)
                {
                    TBarRules.RiderSeat(seat, out float3 _, out quaternion rot);
                    float3 up = math.mul(math.mul(p.StickRot, rot), math.up());
                    Check(up.y > 0.99999f, "TB-4", $"yaw {yawDeg}, seat {seat}: the rider leans, up.y {F(up.y)}");
                    float3 d = Feet(p, seat) - bar;
                    Check(math.abs(d.y + TBarRules.CrossbarM) < 1e-3f, "TB-4", $"seat {seat}: the crossbar is {F(-d.y)} m over the feet");
                    Check(math.abs(math.dot(d, fwd) - TBarRules.FeetAheadM) < 1e-3f, "TB-4", $"seat {seat}: the feet are {F(math.dot(d, fwd))} m ahead");
                    float side = seat == 0 ? -TBarRules.SeatHalfM : TBarRules.SeatHalfM;
                    Check(math.abs(math.dot(d, right) - side) < 1e-3f, "TB-4", $"seat {seat}: {F(math.dot(d, right))} m to the side");
                }
            }
        }

        private static void Tb5EaseContinuity()
        {
            // 30 fps at game speed 3: 0.25 m a frame. The steepest smoothstep slope is 1.5 / 2.5 m, so 0.15 a frame.
            const float step = 0.25f;
            foreach (bool loaded in new[] { false, true })
            {
                float prev = TBarRules.Engage(0f, 20f, loaded);
                Check(prev == 0f, "TB-5", "a bar starts at rest");
                for (float s = step; s < 60f; s += step)
                {
                    float b = TBarRules.Engage(s, 20f, loaded);
                    Check(math.abs(b - prev) <= 0.151f, "TB-5", $"loaded {loaded}, s {F(s)}: b jumps from {F(prev)} to {F(b)}");
                    Check(b >= 0f && b <= 1f, "TB-5", $"b out of range: {F(b)}");
                    prev = b;
                }
            }
        }

        private static void Tb6ReadyBeforeBoarding()
        {
            // the board window of every lift: -1.0 to +6.0 m around the load point (SkiLiftDayRules)
            for (float d = -1.5f; d <= 6.0f; d += 0.1f)
            {
                float empty = TBarRules.Engage(20f + d, 20f, false), loaded = TBarRules.Engage(20f + d, 20f, true);
                Check(empty > 0.99999f, "TB-6", $"{F(d)} m after the load point an empty bar has b {F(empty)}");
                Check(math.abs(empty - loaded) < 1e-6f, "TB-6", $"{F(d)} m: seating moves the bar ({F(empty)} to {F(loaded)})");
            }
            Check(TBarRules.Engage(20f - TBarRules.LoadEaseFromM, 20f, false) == 0f, "TB-6", "the ease starts at 4.0 m before the load point");
        }

        private static void Tb7EmptyAfterWindow()
        {
            Check(TBarRules.Engage(20f + 8.5f, 20f, false) < 1e-6f, "TB-7", "an empty bar is at rest 8.5 m after the load point");
            Check(TBarRules.Engage(20f + 8.5f, 20f, true) == 1f, "TB-7", "a loaded bar keeps pulling");
        }

        private static void Tb8Release()
        {
            Check(TBarRules.Engage(300f, 20f, false, 0f) == 1f, "TB-8", "the release starts from the pulling pose");
            Check(TBarRules.Engage(300f, 20f, false, TBarRules.ReleaseS) == 0f, "TB-8", "the release ends at rest");
            Check(TBarRules.Engage(300f, 20f, true, 0.5f) == 1f, "TB-8", "a bar with riders on never releases");
            float after = TBarRules.LetGoM - TBarRules.ReleaseS * TBarRules.SpeedMps;
            Check(after >= 1.99f, "TB-8", $"let go at the last place: at rest {F(after)} m before the top wheel");
        }

        private static void Tb9UnloadAtSpeed8()
        {
            // the unload check runs every 8 render frames; at game speed 8 the bar moves up to `step` between two checks
            foreach (float fps in new[] { 60f, 30f })
            {
                float step = 8f / fps * 8f * TBarRules.SpeedMps, worst = float.MaxValue;
                for (float phase = 0f; phase < 1f; phase += 0.01f)
                {
                    float s = 100f + phase * step;
                    while (!TBarRules.UnloadDue(s, 200f))
                        s += step;
                    worst = math.min(worst, 200f - s);
                }
                Report.Add($"unload at speed 8, {fps:F0} fps: a check every {F(step)} m, the latest riders step off {F(worst)} m before the top wheel");
                if (fps == 60f)
                    Check(worst >= TBarRules.LetGoM, "TB-9", $"60 fps: a rider is carried to {F(worst)} m before the wheel");
                Check(worst - TBarRules.ReleaseS * TBarRules.SpeedMps > 1f, "TB-9", $"{fps} fps: the bar is not at rest 1 m before the wheel ({F(worst)})");
            }
        }

        private static void Tb10BandTable()
        {
            // the table leaves out the feet 0.18 m ahead: that adds grade x 0.18
            var rows = new[] { (0f, 3.31f, 5.11f), (0.15f, 3.21f, 4.93f), (0.25f, 3.14f, 4.82f), (0.30f, 3.11f, 4.76f), (0.45f, 3.01f, 4.59f), (-0.10f, 3.38f, 5.22f) };
            foreach ((float g, float lo, float hi) in rows)
            {
                float a = TBarRules.RopeHeight(TBarRules.RestReachM, g) - g * TBarRules.FeetAheadM;
                float z = TBarRules.RopeHeight(TBarRules.MaxReachM, g) - g * TBarRules.FeetAheadM;
                Check(math.abs(a - lo) < 0.011f && math.abs(z - hi) < 0.011f, "TB-10", $"grade {F(g)}: band {F(a)} to {F(z)}, the plan says {lo} to {hi}");
            }
        }

        private static void Tb11BandInverse()
        {
            for (int g = -5; g <= 45; g += 5)
            {
                float grade = g / 100f, min = TBarRules.RopeMin(grade), max = TBarRules.RopeMax(grade);
                Check(min < max, "TB-11", $"grade {g} %: no band ({F(min)} to {F(max)})");
                var snow = new Slope { Grade = grade };
                foreach (float h in new[] { min, max })
                {
                    float reach = TBarRules.RawReach(ref snow, new float3(0f, 100f + h - TBarRules.TrackMidLiftM, 0f), s_Up);
                    Check(TBarRules.BandRefusal(reach - 0.003f + (h == min ? 0.003f : 0f), reach - (h == max ? 0.003f : 0f)) == TBarRefusal.None, "TB-11",
                        $"grade {g} %, rope {F(h)}: reach {F(reach)} is refused although the rope is inside the band");
                }
            }
            Check(TBarRules.BandRefusal(2.57f, 3f) == TBarRefusal.Band, "TB-11", "feet 3 cm in the snow: refused");
            Check(TBarRules.BandRefusal(3f, 4.42f) == TBarRefusal.Band, "TB-11", "less than 5 cm of reach left: refused");
        }

        private static void Tb12StationRope()
        {
            Check(TBarRules.RopeMin(0f) <= TBarRules.StationRopeM, "TB-12", $"the station rope {TBarRules.StationRopeM} is under the band's floor {F(TBarRules.RopeMin(0f))}");
            var bare = new Slope();
            float reach = TBarRules.RawReach(ref bare, new float3(0f, 100f + TBarRules.StationRopeM, 0f), s_Up);
            Check(math.abs(reach - 2.692f) < 0.002f, "TB-12", $"the reach at a station without a track: {F(reach)}");
            float onTrack = TBarRules.RawReach(ref bare, new float3(0f, 100f + TBarRules.StationRopeM - TBarRules.TrackLift(TBarRules.HalfGaugeM), 0f), s_Up);
            Report.Add($"station: reach {F(reach)} on bare ground, {F(onTrack)} on the track (rest {TBarRules.RestReachM}): the feet miss by {F(TBarRules.ReachError(onTrack))} m");
            Check(math.abs(TBarRules.ReachError(onTrack)) <= TBarRules.SinkM, "TB-12", $"on the track the feet miss by {F(TBarRules.ReachError(onTrack))} m");
        }

        private static void Tb13Towers()
        {
            int At(float grade, float bend = 0f) => TBarRules.PickTower(TBarRules.RopeMin(grade), TBarRules.RopeMax(grade), bend);
            for (int g = 0; g <= 45; g += 5)
                Check(At(g / 100f) == TBarRules.Tower44, "TB-13", $"even grade {g} %: tower {At(g / 100f)}, expected the 44");
            Check(TBarRules.PickTower(4.6f, 4.8f) == TBarRules.Tower48, "TB-13", "over a bump: the 48");
            Check(TBarRules.PickTower(3.4f, 4.2f) == TBarRules.Tower41, "TB-13", "steep or next to a station: the 41");
            Check(TBarRules.PickTower(4.15f, 4.35f) == TBarRules.TowerNone, "TB-13", "between two heights: none");
            Check(TBarRules.PickTower(4.6f, 4.8f, 0.05f) == TBarRules.TowerNone, "TB-13", "the 48 has no wheels over the rope");
            Check(TBarRules.PickTower(3.4f, 4.8f, 0.13f) == TBarRules.Tower44, "TB-13", "a hollow of 7.4 degrees: a hold-down 44");
            Check(TBarRules.PickTower(3.4f, 4.8f, 0.15f) == TBarRules.TowerNone, "TB-13", "a hollow of 8.6 degrees: none");
            Check(TBarRules.TowerMesh(TBarRules.Tower44, true) == "SkiTBarTower44HoldA" && TBarRules.TowerMesh(TBarRules.Tower41, false) == "SkiTBarTower41A" &&
                  TBarRules.TowerMesh(TBarRules.Tower48, true) == "SkiTBarTower48A", "TB-13", "the model names");
        }

        private static float[] Even(float grade, int n, float step)
        {
            var h = new float[n];
            for (int i = 0; i < n; i++)
                h[i] = 100f + grade * i * step;
            return h;
        }

        private static void Tb14GradeAndDown()
        {
            const float step = 2f;
            TBarRefusal Of(float[] h) => TBarRules.LineRefusal((h.Length - 1) * step, h, h, h, step, false, 0f);
            Check(Of(Even(0.45f, 101, step)) == TBarRefusal.None, "TB-14", "45 % everywhere is allowed");
            Check(Of(Even(0.46f, 101, step)) == TBarRefusal.Grade, "TB-14", "46 % is refused");
            float[] bump = Even(0.2f, 101, step);
            for (int i = 50; i < 101; i++)
                bump[i] += 3f;   // a 3 m step in 2 m: 35 % over 20 m
            Check(Of(bump) == TBarRefusal.None, "TB-14", "a short steep step under 45 % over 20 m is allowed");
            Check(Of(Even(-0.05f, 101, step)) == TBarRefusal.None, "TB-14", "5 % down is allowed");
            Check(Of(Even(-0.06f, 101, step)) == TBarRefusal.Downhill, "TB-14", "6 % down is refused");
            float[] dip = Even(0.2f, 101, step);
            for (int i = 50; i < 101; i++)
                dip[i] -= 3f;    // over 10 m: up 2, down 3
            Check(Of(dip) == TBarRefusal.Downhill, "TB-14", "a drop of 1 m over 10 m is refused");
            Check(math.abs(TBarRules.MaxGradeDown(Even(0.2f, 101, step), step, 10f) + 0.2f) < 1e-3f, "TB-14", "an even climb has a negative fall");
            Check(TBarRules.MaxGradeUp(null, step, 20f) == 0f && TBarRules.MaxGradeUp(new[] { 1f }, step, 20f) == 0f, "TB-14", "no samples: 0");
        }

        private static void Tb15TiltAndRest()
        {
            const float step = 2f;
            float[] mid = Even(0.2f, 101, step);
            float[] Side(float tilt, int from, int to)
            {
                var h = (float[])mid.Clone();
                for (int i = from; i < to; i++)
                    h[i] += tilt * (TBarRules.TrackOuterM - TBarRules.TrackInnerM);
                return h;
            }
            TBarRefusal Of(float[] left, bool road = false, float water = 0f, float len = 200f) => TBarRules.LineRefusal(len, mid, left, mid, step, road, water);
            Check(Of(Side(0.15f, 0, 101)) == TBarRefusal.None, "TB-15", "15 % of tilt is allowed");
            Check(Of(Side(0.17f, 0, 101)) == TBarRefusal.Tilt && Of(Side(-0.17f, 0, 101)) == TBarRefusal.Tilt, "TB-15", "17 % to either side is refused");
            Check(Of(Side(0.30f, 40, 42)) == TBarRefusal.None, "TB-15", "30 % over 2 samples of a 10 m stretch is allowed");
            Check(Of(Side(0.30f, 40, 46)) == TBarRefusal.Tilt, "TB-15", "30 % over 10 m is refused");
            Check(Of(mid, road: true) == TBarRefusal.Road, "TB-15", "a road is refused");
            Check(Of(mid, water: 0.11f) == TBarRefusal.Water && Of(mid, water: 0.1f) == TBarRefusal.None, "TB-15", "water over 0.1 m is refused");
            Check(Of(mid, len: 79f) == TBarRefusal.TooShort && Of(mid, len: 80f) == TBarRefusal.None, "TB-15", "80 m is the shortest line");
            Check(Of(mid, len: 1201f) == TBarRefusal.TooLong && Of(mid, len: 1200f) == TBarRefusal.None, "TB-15", "1,200 m is the longest line");
            Check(Of(Side(0.3f, 0, 101), road: true, water: 1f, len: 50f) == TBarRefusal.TooShort, "TB-15", "the length is named first");
        }

        private static void Tb16Keys()
        {
            var seen = new HashSet<string>();
            foreach (TBarRefusal r in (TBarRefusal[])Enum.GetValues(typeof(TBarRefusal)))
            {
                string key = TBarRules.KeyOf(r);
                Check((key == null) == (r == TBarRefusal.None), "TB-16", $"{r} has the key '{key}'");
                Check(key == null || seen.Add(key), "TB-16", $"the key {key} is used twice");
            }
        }

        /// <summary>A line along a slope with long waves, towers 20 m from both stations and 40 m apart: every bar on it keeps the riders' feet on
        /// the snow under a sagging rope. The first tower must stand close: the rope leaves the station only 4 cm over the band's floor, and
        /// the sag of a 40 m first span takes it below on a gentle slope (the second half of the test).</summary>
        private static void Tb17WholeLines()
        {
            foreach (float grade in new[] { 0.10f, 0.25f, 0.45f })
                foreach (float wave in new[] { 0f, 0.25f })
                {
                    float Ground(float z) => 100f + grade * z + wave * math.sin(z * 2f * math.PI / 120f);
                    TBarRefusal Of(float[] at, out float min, out float max)
                    {
                        min = float.MaxValue;
                        max = float.MinValue;
                        float RopeOver(int i) => i == 0 || i == at.Length - 1 ? TBarRules.StationRopeM : TBarRules.TowerRopeM(TBarRules.Tower44);
                        var snow = new LineGround { Grade = grade, Wave = wave };
                        for (float z = TBarRules.LoadPointM; z < at[at.Length - 1] - TBarRules.UnloadFromM; z += 0.5f)
                        {
                            int i = 0;
                            while (z > at[i + 1])
                                i++;
                            float span = at[i + 1] - at[i], t = (z - at[i]) / span;
                            float rope = math.lerp(Ground(at[i]) + RopeOver(i), Ground(at[i + 1]) + RopeOver(i + 1), t) - 4f * TBarRules.SagM(span) * t * (1f - t);
                            float reach = TBarRules.RawReach(ref snow, new float3(0f, rope, z), s_Up);
                            min = math.min(min, reach);
                            max = math.max(max, reach);
                        }
                        return TBarRules.BandRefusal(min, max);
                    }
                    TBarRefusal line = Of(new[] { 0f, 20f, 60f, 100f, 140f, 180f, 220f, 240f }, out float min, out float max);
                    if (grade == 0.10f)
                        Check(Of(new[] { 0f, 40f, 80f, 120f }, out float low, out float _) == TBarRefusal.Band || wave == 0f, "TB-17",
                            $"a 40 m first span at 10 % with waves: reach from {F(low)}, expected under the band");
                    Report.Add($"line at {grade * 100f:F0} %, waves {wave:F2} m: reach {F(min)} to {F(max)}");
                    Check(line == TBarRefusal.None, "TB-17", $"grade {F(grade)}, waves {F(wave)}: reach {F(min)} to {F(max)}");
                }
        }

        private struct LineGround : ITBarGround
        {
            public float Grade, Wave;
            public float HeightAt(float2 xz) => 100f + Grade * xz.y + Wave * math.sin(xz.y * 2f * math.PI / 120f) + TBarRules.TrackLift(TBarRules.HalfGaugeM);
        }

        private static void Tb18EmptyRow()
        {
            float lo = float.MaxValue, hi = float.MinValue, near = float.MaxValue;
            for (int i = 0; i < 160; i++)
            {
                float a = TBarRules.EmptyYaw(i);
                lo = math.min(lo, a);
                hi = math.max(hi, a);
                near = math.min(near, math.abs(a - TBarRules.EmptyYaw(i + 1)));
            }
            Check(lo >= -TBarRules.EmptyYawMaxRad && hi <= TBarRules.EmptyYawMaxRad && hi - lo > 1.8f * TBarRules.EmptyYawMaxRad, "TB-18", $"turns from {F(lo)} to {F(hi)}");
            Check(near > math.radians(8f), "TB-18", $"two neighbors differ by only {F(math.degrees(near))} degrees");
            Check(TBarRules.TrackLift(0f) == 0f && math.abs(TBarRules.TrackLift(1.6f) - 0.10f) < 1e-4f && math.abs(TBarRules.TrackLift(2.65f) - 0.05f) < 1e-4f,
                "TB-18", "the track's lift: 0 beside it, 0.10 in the middle, 0.05 at the edge");
        }

        // ---- the lift tool's plan (LiftTowerPlanner.SampleBand, LiftLineInput.TBarLine)

        /// <summary>The ground of a line by meters from the base and to the right looking uphill.</summary>
        private delegate float Hill(float up, float right);

        /// <summary>The base stands on 12 m of level ground, then the hill at <paramref name="grade"/> to <paramref name="level"/> m before
        /// the top.</summary>
        private static float Even(float s, float length, float grade, float level) => 100f + grade * math.max(0f, math.min(s, length - level) - 12f);

        /// <summary>The line as the lift tool plans it: a station at both ends, 3.40 m of rope over the ends, the ropes anchored inside the
        /// stations. <paramref name="baseIsB"/>: the player clicked the top first.</summary>
        private static LiftTowerPlan PlanOf(Hill hill, float length, out LiftTerrainSampler ground, bool baseIsB = false, float topRope = TBarRules.StationRopeM)
        {
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For("tbar");
            float yBase = hill(0f, 0f), yTop = hill(length, 0f);
            float3 low = new float3(0f, yBase, 0f), high = new float3(0f, yTop, length);
            float runBase = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base).RopeAnchorRunM;
            float runTop = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Top).RopeAnchorRunM;
            LiftLineEdit edit = baseIsB
                ? new LiftLineEdit(c, high, low, yTop + topRope, yBase + TBarRules.StationRopeM) { AnchorRunA = runTop, AnchorRunB = runBase }
                : new LiftLineEdit(c, low, high, yBase + TBarRules.StationRopeM, yTop + topRope) { AnchorRunA = runBase, AnchorRunB = runTop };
            LiftTerrainSampler at = (s, l) => { float3 p = edit.PointAt(s, l); return hill(p.z, p.x); };
            ground = at;
            edit.BaseIsB = baseIsB;
            return edit.Replan(at, (s, l) => { float3 p = edit.PointFromB(s, l); return hill(p.z, p.x); });
        }

        private struct HillGround : ITBarGround
        {
            public Hill Hill;
            public float Length;
            public bool Winter;   // the most snow the track can show, else the track as drawn on little snow
            public float HeightAt(float2 xz)
            {
                float s = math.clamp(xz.y, 0f, Length);
                return Hill(s, xz.x) + TBarRules.TrackMidLiftM + (Winter ? TBarRules.WinterLift(math.min(s, Length - s)) : 0f);
            }
        }

        /// <summary>The shortest reach on the deepest snow and the longest on the least, every 0.5 m of the ride (from the stub tip to the
        /// place where the riders step off). <paramref name="baseIsB"/>: the plan runs from the top, the hill still from the base.</summary>
        private static void Reach(LiftTowerPlan plan, Hill hill, out float min, out float max, float toM = float.MaxValue, bool baseIsB = false)
        {
            var deep = new HillGround { Hill = hill, Length = plan.LengthM, Winter = true };
            var thin = new HillGround { Hill = hill, Length = plan.LengthM };
            min = float.MaxValue;
            max = float.MinValue;
            for (float s = 0f; s <= math.min(toM, plan.LengthM - 1f); s += 0.5f)
            {
                float along = baseIsB ? plan.LengthM - s : s;
                int span = 0;
                while (along > plan.Nodes[span + 1].AlongM)
                    span++;
                var rope = new float3(TBarRules.HalfGaugeM, plan.RopeAt(span, along), s);
                min = math.min(min, TBarRules.RawReach(ref deep, rope, s_Up));
                max = math.max(max, TBarRules.RawReach(ref thin, rope, s_Up));
            }
        }

        private const float ReachTolM = 0.04f;   // the planner's 0.01, and the ground between two of its samples

        private static bool Holds(float min, float max) =>
            min >= TBarRules.RideReachMinM - ReachTolM && max <= TBarRules.MaxReachM;

        private static string Towers(LiftTowerPlan plan)
        {
            var names = new List<string>();
            for (int i = 1; i < plan.Nodes.Length - 1; i++)
                names.Add(plan.Nodes[i].AlongM.ToString("F1", CultureInfo.InvariantCulture) + " " + plan.Constants.NameOf(plan.Nodes[i].Member, plan.Nodes[i].Head).Replace("SkiTBarTower", string.Empty));
            return string.Join(", ", names);
        }

        /// <summary>Every grade a T-bar may have, short to long: the bars reach the riders over the whole ride, the first and the last tower
        /// stand near the stations, and the 44 is the tower of an even slope.</summary>
        private static void Tb19PlannedLines()
        {
            foreach (float grade in new[] { 0.02f, 0.10f, 0.20f, 0.30f, 0.40f, 0.45f })
                foreach (float length in new[] { 100f, 241f, 452f, 1200f })
                    foreach (float wave in new[] { 0f, 0.25f })
                    {
                        Hill hill = (s, r) => Even(s, length, grade, 14f) + (s > 12f && s < length - 14f ? wave * math.sin((s - 12f) * 2f * math.PI / 60f) * math.saturate((s - 12f) / 20f) * math.saturate((length - 14f - s) / 20f) : 0f);
                        LiftTowerPlan plan = PlanOf(hill, length, out LiftTerrainSampler ground);
                        string line = $"{grade * 100f:F0} %, {length:F0} m, waves {F(wave)}";
                        TBarRefusal refusal = LiftLineInput.TBarLine(plan, false, false, ground, false, null);
                        // waves of 0.25 m add up to 3 % of grade: over the limit at 45 %, and downhill at 2 % is still under 5 %
                        if (wave > 0f && grade > 0.44f)
                            continue;
                        Check(refusal == TBarRefusal.None, "TB-19", $"{line}: {refusal}, towers {Towers(plan)}");
                        Reach(plan, hill, out float min, out float max);
                        Check(Holds(min, max), "TB-19", $"{line}: reach {F(min)} to {F(max)}, towers {Towers(plan)}");
                        int last = plan.Nodes.Length - 2;
                        float first = plan.Nodes[1].AlongM, end = length - plan.Nodes[last].AlongM;
                        Check(first >= TBarRules.FirstTowerM - 0.01f && end >= TBarRules.FirstTowerM - 0.01f, "TB-19", $"{line}: towers {F(first)} and {F(end)} m from the stations");
                        Check(first <= 30f && end <= 30f, "TB-19", $"{line}: the end towers stand {F(first)} and {F(end)} m from the stations");
                        if (wave == 0f)
                        {
                            int other = 0;
                            for (int i = 2; i < last; i++)
                                other += plan.Nodes[i].Member == TBarRules.Tower44 ? 0 : 1;
                            Check(other <= 1, "TB-19", $"{line}: {other} inner towers are not the 44: {Towers(plan)}");
                            if (length < 1000f)
                                Report.Add($"plan at {line}: reach {F(min)} to {F(max)}, {plan.Verdict}, towers {Towers(plan)}");
                        }
                    }
        }

        /// <summary>A bump under mid-span: towers at even distances would push the riders under the snow (the look test's line did), the
        /// planner puts a tower on it or a taller one beside it.</summary>
        private static void Tb20Bump()
        {
            foreach (float high in new[] { 0.6f, 1.0f, 1.5f })
                foreach (float at in new[] { 100f, 121f, 143f })
                {
                    Hill hill = (s, r) => Even(s, 242f, 0.20f, 14f) + high * math.exp(-(s - at) * (s - at) / (12f * 12f));
                    LiftTowerPlan plan = PlanOf(hill, 242f, out LiftTerrainSampler ground);
                    TBarRefusal refusal = LiftLineInput.TBarLine(plan, false, false, ground, false, null);
                    Reach(plan, hill, out float min, out float max);
                    string line = $"a bump of {F(high)} m at {at:F0} m";
                    Check(refusal == TBarRefusal.None && Holds(min, max), "TB-20", $"{line}: {refusal}, reach {F(min)} to {F(max)}, towers {Towers(plan)}");
                    Report.Add($"{line}: reach {F(min)} to {F(max)}, towers {Towers(plan)}");
                    // the same towers with the bump in the middle of a span
                    var even = new LiftTowerPlanner().PlanFixed((s, l) => hill(s, l), 242f, hill(0f, 0f) + 3.4f, hill(242f, 0f) + 3.4f, plan.Constants,
                        new[] { 20f, at - 22.5f, at + 22.5f, 222f }, new[] { 1, 1, 1, 1 }, null, assign: false);
                    Reach(even, hill, out float low, out float _);
                    Check(low >= TBarRules.RideReachMinM || !even.Clear, "TB-20", $"{line} in mid-span: the plan reads clear at a reach of {F(low)}");
                    Check(high < 0.9f || (low < TBarRules.RideReachMinM && !even.Clear), "TB-20", $"{line} in mid-span: reach {F(low)}, the test does not bind");
                }
        }

        /// <summary>Two meters of snow: the drawn snow rises by WinterLiftM and no more, and a planned line keeps its reach on it. A line that
        /// the planner calls clear is never short on snow, and one planned without the snow would be.</summary>
        private static void Tb21Snow()
        {
            Check(TBarRules.WinterLift(0f) == 0f && TBarRules.WinterLift(TBarRules.WinterLiftFromM) == TBarRules.WinterLiftM &&
                  TBarRules.WinterLift(float.PositiveInfinity) == TBarRules.WinterLiftM, "TB-21", "the snow counts from the stations on");
            foreach (float grade in new[] { 0.05f, 0.15f, 0.26f, 0.45f })
            {
                Hill hill = (s, r) => Even(s, 300f, grade, 14f);
                LiftTowerPlan plan = PlanOf(hill, 300f, out LiftTerrainSampler _);
                Reach(plan, hill, out float min, out float _);
                Check(plan.Clear && min >= TBarRules.RideReachMinM - ReachTolM, "TB-21", $"{grade * 100f:F0} % on 2 m of snow: reach from {F(min)}, towers {Towers(plan)}");
                for (int q = 0; q < plan.SampleAlongM.Length; q++)
                {
                    float s = plan.SampleAlongM[q];
                    if (s < TBarRules.WinterLiftFromM || s > 300f - TBarRules.WinterLiftFromM)
                        continue;
                    float floor = plan.SampleHighM[q] + plan.SampleFloorM[q] + plan.Constants.CarrierDropM;
                    float feet = hill(s - TBarRules.FeetBehindM(TBarRules.RideReachMinM), TBarRules.HalfGaugeM);
                    Check(floor >= TBarRules.RideRopeY(feet, TBarRules.RideReachMinM) + TBarRules.WinterLiftM - 1e-3f, "TB-21", $"the floor at {s:F0} m leaves the snow out");
                }
            }
        }

        /// <summary>One line per refusal, and the ones that are fine. Side = meters to the right looking uphill.</summary>
        private static void Tb22Refusals()
        {
            TBarRefusal Of(Hill hill, float length = 242f, bool road = false, float water = 0f, float topRope = TBarRules.StationRopeM, bool loose = false)
            {
                TBarRefusal[] both = new TBarRefusal[2];
                for (int i = 0; i < 2; i++)
                {
                    LiftTowerPlan plan = PlanOf(hill, length, out LiftTerrainSampler ground, i == 1, topRope);
                    both[i] = LiftLineInput.TBarLine(plan, i == 1, loose, ground, road, (s, l) => water);
                }
                Check(both[0] == both[1], "TB-22", $"{both[0]} drawn from the base, {both[1]} drawn from the top");
                return both[0];
            }
            Hill even = (s, r) => Even(s, 242f, 0.2f, 14f);
            void Is(TBarRefusal want, TBarRefusal got, string what) => Check(got == want, "TB-22", $"{what}: {got}, expected {want}");
            Is(TBarRefusal.None, Of(even), "an even slope of 20 %");
            Is(TBarRefusal.TooShort, Of((s, r) => Even(s, 70f, 0.1f, 14f), 70f), "70 m");
            Is(TBarRefusal.None, Of((s, r) => Even(s, 70f, 0.1f, 14f), 70f, loose: true), "a new section of 70 m on a built line");
            Is(TBarRefusal.TooLong, Of((s, r) => Even(s, 1300f, 0.1f, 14f), 1300f), "1,300 m");
            Is(TBarRefusal.Grade, Of((s, r) => Even(s, 242f, 0.5f, 14f)), "50 %");
            Is(TBarRefusal.Downhill, Of((s, r) => Even(s, 242f, 0.1f, 14f) - 4f * math.exp(-(s - 120f) * (s - 120f) / 144f)), "a valley");
            Is(TBarRefusal.Tilt, Of((s, r) => even(s, r) + (s > 60f && s < 180f ? 0.2f * r : 0f)), "20 % to the side");
            Is(TBarRefusal.None, Of((s, r) => even(s, r) + 0.08f * r * math.saturate((s - 30f) / 20f) * math.saturate((212f - s) / 20f)), "8 % to the right");
            Is(TBarRefusal.None, Of((s, r) => even(s, r) - 0.08f * r * math.saturate((s - 30f) / 20f) * math.saturate((212f - s) / 20f)), "8 % to the left");
            Is(TBarRefusal.Road, Of(even, road: true), "a road");
            Is(TBarRefusal.Water, Of(even, water: 0.3f), "water");
            Is(TBarRefusal.TopEdge, Of((s, r) => Even(s, 242f, 0.3f, 0f)), "30 % up to the top station");
            Is(TBarRefusal.Band, Of((s, r) => Even(s, 242f, 0.1f, 20f), topRope: 7f), "a top station 3.6 m over the ground");
            Check(LiftLineInput.TBarLine(null, false, false, null, true, null) == TBarRefusal.None, "TB-22", "no plan is no refusal");
        }

        /// <summary>The base is the station with that role, else the lower end. The plan does not depend on the end clicked first.</summary>
        private static void Tb23SameEitherWay()
        {
            StationRole? none = null, b = StationRole.Base, t = StationRole.Top;
            Check(!LiftLineInput.BaseIsB(none, none, 10f, 20f) && LiftLineInput.BaseIsB(none, none, 20f, 10f), "TB-23", "without a role the lower end is the base");
            Check(!LiftLineInput.BaseIsB(b, t, 20f, 10f) && LiftLineInput.BaseIsB(t, b, 10f, 20f), "TB-23", "the roles win over the heights");
            Check(LiftLineInput.BaseIsB(t, none, 10f, 20f) && !LiftLineInput.BaseIsB(none, t, 20f, 10f) && LiftLineInput.BaseIsB(none, b, 10f, 20f), "TB-23", "one role is enough");
            Hill hill = (s, r) => Even(s, 333f, 0.24f, 14f) + 0.05f * r + 0.4f * math.sin(s / 17f) * math.saturate((s - 12f) / 20f) * math.saturate((319f - s) / 20f);
            LiftTowerPlan up = PlanOf(hill, 333f, out LiftTerrainSampler _), down = PlanOf(hill, 333f, out LiftTerrainSampler _, true);
            bool same = up.Nodes.Length == down.Nodes.Length;
            for (int i = 0; same && i < up.Nodes.Length; i++)
            {
                LiftPlanNode m = down.Nodes[down.Nodes.Length - 1 - i];
                same = up.Nodes[i].Member == m.Member && math.abs(up.Nodes[i].AlongM - (333f - m.AlongM)) < 0.01f;
            }
            Check(same, "TB-23", $"from the base {Towers(up)}; from the top {Towers(down)}");
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For("tbar");
            Check(LiftLineInput.MinLengthM(c, true) == 80f && LiftLineInput.MinLengthM(c, false) == 80f && LiftLineInput.MinLengthM(c, false, true) == 20f, "TB-23", "80 m, or 20 m for a section");
            Check(c.StubSnapM < TBarRules.FirstTowerM && c.StationClearM == TBarRules.FirstTowerM, "TB-23", "the first tower stands outside the station's snap distance");
        }

        /// <summary>The hills of TB-19 with waves, bumps and dips, at many lengths: every one that is not refused.</summary>
        private static IEnumerable<(string Name, Hill Hill, float Length)> Lines()
        {
            foreach (float grade in new[] { 0.02f, 0.10f, 0.20f, 0.30f, 0.42f })
                for (float length = 80f; length < 480f; length += 23.7f)
                    foreach (float high in new[] { 0f, 0.8f, 1.6f, -0.8f })
                    {
                        float len = length, g = grade, h = high, at = 0.45f * length;
                        yield return ($"{g * 100f:F0} %, {len:F1} m, bump {F(h)}", (s, r) => Even(s, len, g, 14f) + h * math.exp(-(s - at) * (s - at) / 144f), len);
                    }
        }

        /// <summary>A line that can be built is sound: no tower is over its cap. The models have one wheel set, so there is nothing a player
        /// could change about the bend.</summary>
        private static void Tb25Bends()
        {
            float support = 0f, hold = 0f, pitch = 0f;
            int built = 0;
            string worst = "none";
            foreach ((string name, Hill hill, float length) in Lines())
            {
                LiftTowerPlan plan = PlanOf(hill, length, out LiftTerrainSampler ground);
                if (LiftLineInput.TBarLine(plan, false, false, ground, false, null) != TBarRefusal.None)
                    continue;
                built++;
                for (int i = 1; i < plan.Nodes.Length - 1; i++)
                {
                    if (plan.Nodes[i].DeflectionDeg > support)
                    {
                        support = plan.Nodes[i].DeflectionDeg;
                        worst = name + ", towers " + Towers(plan);
                    }
                    hold = math.min(hold, plan.Nodes[i].DeflectionDeg);
                    pitch = math.max(pitch, math.abs(plan.Nodes[i].PitchDeg));
                }
                Check(plan.Sound, "TB-25", $"{name}: {plan.Verdict}, {LiftLineInput.PlanKey(plan, out float _)}");
            }
            Check(built > 200, "TB-25", $"only {built} lines were planned");
            Report.Add($"bends of {built} lines: support up to {F(support)}, hold-down up to {F(-hold)}, rope pitch up to {F(pitch)} degrees; the most at {worst}");
        }

        private static void Tb26Spans()
        {
            foreach ((string name, Hill hill, float length) in Lines())
            {
                LiftTowerPlan plan = PlanOf(hill, length, out LiftTerrainSampler _);
                for (int i = 0; i < plan.Spans.Length; i++)
                    Check(plan.Spans[i].LengthM >= TBarRules.SpanMinM - 0.02f, "TB-26", $"{name}: a span of {F(plan.Spans[i].LengthM)} m, towers {Towers(plan)}");
            }
        }

        /// <summary>The fit reads a built line from its first node, at the towers' own places. It keeps the tool's towers, read from either
        /// end, and the hub's low-span row stays away from them. A line 0.2 m under its floor is not kept: 0.5 m would be its whole floor.</summary>
        private static void Tb27Keep()
        {
            foreach ((string name, Hill hill, float length) in Lines())
            {
                LiftTowerPlan plan = PlanOf(hill, length, out LiftTerrainSampler ground);
                if (LiftLineInput.TBarLine(plan, false, false, ground, false, null) != TBarRefusal.None)
                    continue;
                for (int way = 0; way < 2; way++)
                {
                    bool down = way == 1;
                    var along = new List<float>();
                    var members = new List<int>();
                    for (int i = 1; i < plan.Nodes.Length - 1; i++)
                    {
                        LiftPlanNode n = plan.Nodes[down ? plan.Nodes.Length - 1 - i : i];
                        along.Add(down ? length - n.AlongM : n.AlongM);
                        members.Add(n.Member);
                    }
                    var planner = new LiftTowerPlanner
                    {
                        StationA = true, StationB = true, BaseAtB = down,
                        EndAnchorRunA = down ? 5.72f : 4.74f, EndAnchorRunB = down ? 4.74f : 5.72f,
                    };
                    LiftTerrainSampler at = (s, l) => down ? hill(length - s, -l) : hill(s, l);
                    float low = hill(0f, 0f) + 3.4f, high = hill(length, 0f) + 3.4f;
                    LiftTowerFit fit = planner.Fit(at, length, down ? high : low, down ? low : high, plan.Constants, along, true, 50f, members);
                    bool same = fit.Mode == LiftFitMode.Kept;
                    for (int i = 0; same && i < members.Count; i++)
                        same = fit.Plan.Nodes[i + 1].Member == members[i];
                    Check(same, "TB-27", $"{name}{(down ? " read from the top" : "")}: {fit.Mode}, margin {F(fit.Plan.MinFloorMarginM)}, towers {Towers(fit.Plan)}, built {Towers(plan)}");
                }
            }
            LiftTowerPlanConstants t = LiftTowerPlanConstants.For("tbar"), fg = LiftTowerPlanConstants.For("fixedGrip");
            Check(LiftTowerPlanner.LowSpan(0.35f, t) && !LiftTowerPlanner.LowSpan(0.45f, t) && LiftTowerPlanner.LowSpan(0f, t), "TB-27", "an empty bar low over the ground is a low span");
            Check(!LiftTowerPlanner.LowSpan(2.55f, fg) && LiftTowerPlanner.LowSpan(2.45f, fg) && LiftTowerPlanner.KeepTol(fg) == 0.5f, "TB-27", "a chairlift keeps its 0.5 m");
        }

        /// <summary>A hill that goes on up behind the top station. The station stands on the lowest ground of the pad that the game draws, and
        /// the riders ski onto level snow. Too steep a hill stays refused.</summary>
        private static void Tb28LevelTop()
        {
            StationDef top = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Top), bas = SkiCatalog.StationOf(top.LiftTypeIndex, StationRole.Base);
            Check(top.LevelsApproach && !bas.LevelsApproach && LiftLineInput.PadReachM(top) == 8f, "TB-28", "the top station levels 8 m in front of its stub tip");
            Check(math.abs(-top.StubTipLocalZ + TBarRules.RideEndM - TBarRules.UnloadFromM) < 1e-3f, "TB-28", "the planner and the riders end the ride at the same place");
            foreach (StationDef st in SkiCatalog.Stations)
                Check(st.LevelsApproach == (st == top), "TB-28", $"{st.Prefab}: levels its approach");
            foreach (StationDef st in SkiCatalog.Stations)
                Check(st.FillsPad == (st == bas) && st.SetsOwnHeight == (st == bas || st == top), "TB-28", $"{st.Prefab}: fills its pad or sets its own height");
            float length = 242f;
            (TBarRefusal, float) Of(Hill raw, bool baseIsB, out LiftTowerPlan plan, out Hill cut)
            {
                float plane = StationAlign.LevelPlane(top, (z, x) => raw(length + z - top.StubTipLocalZ, x));
                Hill after = cut = (s, r) => LiftLineInput.PadGround(raw(s, r), math.abs(length - s), top, plane);
                LiftTowerPlanConstants c = LiftTowerPlanConstants.For("tbar");
                float3 low = new float3(0f, raw(0f, 0f), 0f), high = new float3(0f, raw(length, 0f), length);
                float ropeTop = LiftLineInput.LevelEndRope(top, high.y, plane, out string _);
                LiftLineEdit edit = baseIsB
                    ? new LiftLineEdit(c, high, low, ropeTop, low.y + 3.4f) { AnchorRunA = top.RopeAnchorRunM, AnchorRunB = bas.RopeAnchorRunM, BaseIsB = true }
                    : new LiftLineEdit(c, low, high, low.y + 3.4f, ropeTop) { AnchorRunA = bas.RopeAnchorRunM, AnchorRunB = top.RopeAnchorRunM, BaseIsB = false };
                LiftTerrainSampler fromA = (s, l) => { float3 p = edit.PointAt(s, l); return raw(p.z, p.x); }, fromB = (s, l) => { float3 p = edit.PointFromB(s, l); return raw(p.z, p.x); };
                fromA = LiftLineInput.PadSampler(fromA, length, false, baseIsB ? top : null, plane, baseIsB ? null : top, plane);
                fromB = LiftLineInput.PadSampler(fromB, length, true, baseIsB ? top : null, plane, baseIsB ? null : top, plane);
                plan = edit.Replan(fromA, fromB);
                return (LiftLineInput.TBarLine(plan, baseIsB, false, fromA, false, null), plane);
            }
            const float wheel = 8f;   // the wheel stands this far past the line's end
            for (int g = 0; g <= 45; g++)
                foreach (float extra in new[] { 0f, 0.6f, 1.2f, 1.8f, 2.4f })   // the first tower does not depend on the line's length
                    foreach (bool baseIsB in new[] { false, true })
                    {
                        length = 242f + extra;
                        float grade = g * 0.01f;
                        Hill raw = (s, r) => Even(s, length + 100f, grade, 0f);
                        (TBarRefusal got, float plane) = Of(raw, baseIsB, out LiftTowerPlan plan, out Hill cut);
                        string line = $"{g} % on past the top, {F(length)} m{(baseIsB ? ", drawn from the top" : "")}";
                        if (g > 38)
                        {
                            Check(got == TBarRefusal.TopEdge, "TB-28", $"{line}: {got}, expected {TBarRefusal.TopEdge}");
                            continue;
                        }
                        float level = grade > 0f ? length + wheel - (12f + (plane - 100f) / grade) : TBarRules.LevelTopM;
                        Check(level >= TBarRules.LevelTopEndM - 0.01f && level <= TBarRules.LevelTopM + 0.01f, "TB-28", $"{line}: level for {F(level)} m before the wheel");
                        Check(math.abs(cut(length + wheel - TBarRules.LevelTopEndM, 0f) - plane) < 1e-3f, "TB-28", $"{line}: the pad is not level");
                        Check(got == TBarRefusal.None && plan.Sound, "TB-28", $"{line}: {got}, {plan.Verdict}, towers {Towers(plan)}");
                        if (baseIsB)
                            continue;
                        Reach(plan, cut, out float min, out float max);
                        Check(Holds(min, max - 0.01f), "TB-28", $"{line}: reach {F(min)} to {F(max)}, towers {Towers(plan)}");   // the planner's 0.01
                        // the bank behind it: from the end of the cut window up to the hill
                        float bank = (raw(length + wheel + TBarRules.TopPadFrontM + TBarRules.PadApronM, 0f) - plane) / TBarRules.PadApronM;
                        Check(bank <= 2.6f * grade + 1e-3f, "TB-28", $"{line}: a bank of {F(bank * 100f)} %");
                        if (extra == 0f && (g % 5 == 0 || g == 22))
                            Report.Add($"{line}: level {F(level)} m, bank {F(bank * 100f)} % and {F(bank * TBarRules.PadApronM)} m high, reach {F(min)} to {F(max)}, towers {Towers(plan)}");
                    }
            length = 242f;
            // a level hilltop behind a slope: the rope clears the edge up to about 24 %, and a steeper one names the top station
            foreach ((float below, TBarRefusal expect) in new[] { (0.23f, TBarRefusal.None), (0.40f, TBarRefusal.TopEdge) })
            {
                (TBarRefusal crest, float _) = Of((s, r) => Even(s, length, below, 0f), false, out LiftTowerPlan _, out Hill _);
                Check(crest == expect, "TB-28", $"a level hilltop behind {below * 100f:F0} %: {crest}, expected {expect}");
            }
            // the station moves over the edge of a hilltop: the way down to its deeper place is the only stretch that takes no line
            foreach ((float below, float most) in new[] { (0.10f, 0f), (0.15f, 1f), (0.20f, 2f), (0.23f, 2f) })
                foreach (float round in new[] { 0.5f, 8f })
                {
                    float refused = 0f;
                    for (float past = -10f; past <= 30f; past += 0.25f)
                    {
                        float edge = length + wheel - past;
                        (TBarRefusal got, float _) = Of((s, r) =>
                        {
                            float u = math.clamp(s - edge + round, 0f, 2f * round);
                            return 150f + below * math.min(s - edge + round, 0f) + below * u - below * u * u / (4f * round);
                        }, false, out LiftTowerPlan _, out Hill _);
                        refused += got == TBarRefusal.None ? 0f : 0.25f;
                    }
                    Report.Add($"over the edge of a hilltop behind {below * 100f:F0} %, rounded over {F(round)} m: no line on {F(refused)} m of 40 m");
                    Check(refused <= most, "TB-28", $"over the edge of a hilltop behind {below * 100f:F0} %, rounded over {F(round)} m: no line on {F(refused)} m");
                }
            // the hill gets flatter where the pad starts: no step at the edge, whatever the slope below it
            foreach ((float below, float on) in new[] { (0.23f, 0.15f), (0.22f, 0.10f), (0.20f, 0.05f) })
            {
                float edge = length - 8f;
                Hill raw = (s, r) => 100f + below * math.min(s, edge) + on * math.max(0f, s - edge);
                (TBarRefusal got, float plane) = Of(raw, false, out LiftTowerPlan plan, out Hill cut);
                string line = $"{below * 100f:F0} % below the pad, {on * 100f:F0} % on it";
                Check(plane <= raw(length + wheel - TBarRules.LevelTopEndM, 0f) + 1e-3f && plane >= raw(edge, 0f) - 1e-3f, "TB-28", $"{line}: the station stands {F(plane - raw(edge, 0f))} m over the start of its pad");
                Check(got == TBarRefusal.None, "TB-28", $"{line}: {got}, {plan.Verdict}, towers {Towers(plan)}");
            }
            // the station that is queued stands at the same height as the open line end
            float slope = 0.18f;
            StationAlign.QueueStation q = StationAlign.PlaceStation(StationAlign.QueueHeightRule, top, new float3(0f, 0f, 300f), quaternion.identity, p => 100f + slope * p.z);
            float byHand = StationAlign.LevelPlane(top, (z, x) => 100f + slope * (300f + z));
            Check(math.abs(q.StationY - byHand) < 0.01f && byHand > 100f + slope * 293f - 0.01f && math.abs(q.RopeY - q.StationY - 3.4f) < 1e-3f, "TB-28", $"the queued station stands at {F(q.StationY)}");
            // a cliff: at most MaxSinkM under the highest ground
            Check(math.abs(StationAlign.LevelPlane(top, (z, x) => z < -10f ? 80f : 100f) - (100f - StationAlign.MaxSinkM)) < 1e-3f, "TB-28", "the station sinks no deeper than its limit");
        }

        // ================================================================ a site measured in the game

        // Ground along x -920, world z: the hill's foot and the top, even between them.
        private static readonly float2[] s_Site =
        {
            new float2(1500f, 592.6f), new float2(1508f, 592.9f), new float2(1516f, 593.1f), new float2(1524f, 593.4f), new float2(1532f, 593.8f),
            new float2(1540f, 594.4f), new float2(1548f, 595f), new float2(1556f, 595.7f), new float2(1564f, 596.6f), new float2(1572f, 597.6f),
            new float2(1580f, 598.7f), new float2(1588f, 599.9f), new float2(1596f, 601.3f), new float2(1860f, 672.3f), new float2(1864f, 673.2f),
            new float2(1868f, 674.1f), new float2(1872f, 675f), new float2(1876f, 675.9f), new float2(1880f, 676.8f), new float2(1884f, 677.7f),
            new float2(1888f, 678.5f), new float2(1892f, 679.4f), new float2(1896f, 680.2f), new float2(1900f, 681f), new float2(1904f, 681.8f),
            new float2(1924f, 686f),
        };

        private static float Site(float z)
        {
            int i = 1;
            while (i < s_Site.Length - 1 && z > s_Site[i].x)
                i++;
            return math.lerp(s_Site[i - 1].y, s_Site[i].y, (z - s_Site[i - 1].x) / (s_Site[i].x - s_Site[i - 1].x));
        }

        /// <summary>The terrain as the game reads it once the pads are drawn: whole cells of 3.5 m, straight between their centers.
        /// <paramref name="shift"/> moves the cells, as at a site elsewhere on the map.</summary>
        private static Func<float, float> Cells(Func<float, float> drawn, float shift = 0f) => z =>
        {
            const float cell = 3.5f;
            float corner = -7168f + 0.5f * cell + shift, at = math.floor((z - corner) / cell) * cell + corner;
            return math.lerp(drawn(at), drawn(at + cell), (z - at) / cell);
        };

        /// <summary>The four orders of building one lift: the line first, both stations first, base then line then top, top then line then base. A
        /// standing station's pad is in the ground (Cells), an open end plans with the pad to come. All four must build, at one height.</summary>
        private static void Tb34BuildOrders()
        {
            StationDef top = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Top), bas = SkiCatalog.StationOf(top.LiftTypeIndex, StationRole.Base);
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For("tbar");
            // the drawn ground against the heights read in the game: a pad 12 m long in the prefab and 1.6 m of fill at the top
            Func<float, float> wasBase = Cells(z => math.abs(z - 1551f) <= 16f ? math.min(Site(z), 594.59f) : Site(z)), wasTop = Cells(z => z >= 1892f ? 680.05f : Site(z));
            foreach ((float z, float y) in new[] { (1559f, 594.6f), (1563f, 594.6f), (1567f, 595.2f), (1571f, 597.4f), (1575f, 598f) })
                Check(math.abs(wasBase(z) - y) <= 0.11f, "TB-34", $"the base's cut at z {z:F0}: {F(wasBase(z))}, read {F(y)}");
            foreach ((float z, float y) in new[] { (1888f, 678.5f), (1892f, 679.4f), (1896f, 680.05f), (1900f, 680.05f) })
                Check(math.abs(wasTop(z) - y) <= 0.11f, "TB-34", $"the top's pad at z {z:F0}: {F(wasTop(z))}, read {F(y)}");
            // and that ground refuses the line, for the same reason whether the top station stands or not
            foreach (bool topStands in new[] { false, true })
            {
                const float from = 1559f, length = 341f;
                float ropeTop = topStands ? 683.45f : Site(1892f) + 3.4f;
                var edit = new LiftLineEdit(c, new float3(0f, 594.6f, 0f), new float3(0f, 680f, length), 597.99f, ropeTop) { AnchorRunA = bas.RopeAnchorRunM, AnchorRunB = top.RopeAnchorRunM, BaseIsB = false };
                LiftTerrainSampler at = (s, l) => from + s < 1700f ? wasBase(from + s) : topStands ? wasTop(from + s) : LiftLineInput.PadGround(Site(from + s), length - s, top, Site(1892f));
                TBarRefusal got = LiftLineInput.TBarLine(edit.Replan(at, (s, l) => at(length - s, -l)), false, false, at, false, null);
                Check(got == TBarRefusal.BaseEdge, "TB-34", $"the long pads{(topStands ? ", the top stands" : "")}: {got}, expected {TBarRefusal.BaseEdge}");
            }
            foreach (float baseZ in new[] { 1512f, 1551f, 1570f })
            foreach (float shift in new[] { 0f, 0.9f, 1.8f, 2.7f })
            {
                const float topZ = 1908f;
                float from = baseZ + 8f, length = topZ - 8f - from;
                float yBase = StationAlign.LevelPlane(bas, (z, x) => Site(baseZ - z)), yTop = StationAlign.LevelPlane(top, (z, x) => Site(topZ + z));
                foreach ((string order, bool baseStands, bool topStands) in new[] { ("line first", false, false), ("stations first", true, true), ("base, line, top", true, false), ("top, line, base", false, true) })
                    foreach (bool baseIsB in new[] { false, true })
                    {
                        Func<float, float> drawn = z => baseStands && z < baseZ + 100f ? LiftLineInput.PadGround(Site(z), math.max(0f, z - from), bas, yBase)
                                                      : topStands && z > topZ - 100f ? LiftLineInput.PadGround(Site(z), math.max(0f, topZ - 8f - z), top, yTop) : Site(z);
                        Func<float, float> terrain = Cells(drawn, shift);
                        float3 low = new float3(0f, terrain(from), 0f), high = new float3(0f, terrain(from + length), length);
                        LiftLineEdit edit = baseIsB
                            ? new LiftLineEdit(c, high, low, yTop + 3.4f, yBase + 3.4f) { AnchorRunA = top.RopeAnchorRunM, AnchorRunB = bas.RopeAnchorRunM, BaseIsB = true }
                            : new LiftLineEdit(c, low, high, yBase + 3.4f, yTop + 3.4f) { AnchorRunA = bas.RopeAnchorRunM, AnchorRunB = top.RopeAnchorRunM, BaseIsB = false };
                        StationDef openA = baseIsB ? (topStands ? null : top) : baseStands ? null : bas, openB = baseIsB ? (baseStands ? null : bas) : topStands ? null : top;
                        float yA = baseIsB ? yTop : yBase, yB = baseIsB ? yBase : yTop;
                        LiftTerrainSampler at = LiftLineInput.PadSampler((s, l) => terrain(from + edit.PointAt(s, l).z), length, false, openA, yA, openB, yB);
                        LiftTowerPlan plan = edit.Replan(at, LiftLineInput.PadSampler((s, l) => terrain(from + edit.PointFromB(s, l).z), length, true, openA, yA, openB, yB));
                        TBarRefusal got = LiftLineInput.TBarLine(plan, baseIsB, false, at, false, null);
                        string line = $"base at z {baseZ:F0}, cells moved {F(shift)} m, {order}{(baseIsB ? ", drawn from the top" : "")}";
                        Check(got == TBarRefusal.None && plan.Sound, "TB-34", $"{line}: {got}, {plan.Verdict}, margin {F(plan.MinFloorMarginM)}, towers {Towers(plan)}");
                        if (!baseIsB && shift == 0f)
                            Report.Add($"{line}: margin {F(plan.MinFloorMarginM)}, towers {Towers(plan)}");
                    }
                Check(BaseFits(bas, yBase, (z, x) => Site(baseZ - z)), "TB-34", $"base at z {baseZ:F0}: the station cannot be placed");
            }
        }

        /// <summary>The placement of a bottom station refuses the ground that its line would refuse, and no other. A steep bank is named
        /// whatever stands at the top.</summary>
        private static void Tb35BasePlacement()
        {
            StationDef bas = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base);
            const float length = 330f;
            var planner = new LiftTowerPlanner();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 100; i++)
                BaseFits(bas, 98.4f, (z, x) => 100f + 0.1f * (bas.StubTipLocalZ - z), planner);
            Report.Add($"the placement check takes {F((float)clock.Elapsed.TotalMilliseconds / 100f)} ms");
            for (int i = 0; i <= 60; i++)
            {
                float grade = i * 0.01f;
                Hill raw = (s, r) => 100f + grade * math.min(s, length - 14f);
                float y = BasePlane(raw);
                Func<float3, float> hill = p => raw(p.z, p.x);
                float3 a = new float3(0f, 100f, 0f), b = new float3(0f, raw(length, 0f), length);
                TBarRefusal With(float ropeTop)
                {
                    var edit = new LiftLineEdit(LiftTowerPlanConstants.For("tbar"), a, b, y + 3.4f, ropeTop) { AnchorRunA = bas.RopeAnchorRunM, AnchorRunB = bas.RopeAnchorRunM, BaseIsB = false };
                    LiftTerrainSampler at = LiftLineInput.PadSampler(hill, edit, false, bas, y, null, float.NaN);
                    return LiftLineInput.TBarLine(edit.Replan(at, LiftLineInput.PadSampler(hill, edit, true, bas, y, null, float.NaN)), false, false, at, false, null);
                }
                TBarRefusal line = With(b.y + 3.4f), bothBad = With(b.y + 7f);
                bool fits = BaseFits(bas, y, (z, x) => raw(bas.StubTipLocalZ - z, -x), planner, new float3(0f, 0f, bas.StubTipLocalZ), quaternion.RotateY(math.PI));
                Check(fits == (line != TBarRefusal.BaseEdge && line != TBarRefusal.Grade), "TB-35", $"{i} %: the placement says {fits}, the line {line}");
                Check((line == TBarRefusal.BaseEdge) == (bothBad == TBarRefusal.BaseEdge), "TB-35", $"{i} %: {line}, and {bothBad} with a bad top");
                Check(i > 30 || line == TBarRefusal.None, "TB-35", $"{i} %: {line}");
                Check(i < 36 || line == (i > 45 ? TBarRefusal.Grade : TBarRefusal.BaseEdge) || i == 45 && line == TBarRefusal.Grade, "TB-35", $"{i} %: {line}");
                if (i % 5 == 0 || i > 28 && i < 38)
                    Report.Add($"base on {i} %: {line}, may be placed {fits}");
            }
            // the ground beside the station counts, not the hill farther up
            TBarRefusal Place(Hill raw) => LiftLineInput.TBarBaseRefusal(bas, BasePlane(raw), (z, x) => raw(bas.StubTipLocalZ - z, -x), planner);
            foreach (float from in new[] { 20f, 30f, 45f })
                foreach (float grade in new[] { 0f, 0.1f, 0.25f })
                {
                    string where = $"{F(grade * 100f)} %, from {F(from)} m on";
                    foreach (float steep in new[] { 0.46f, 0.6f, 1f })
                        Check(Place((s, r) => 100f + grade * s + (steep - grade) * math.max(0f, s - from)) != TBarRefusal.Grade, "TB-35", $"{where} {F(steep * 100f)} %: the base is refused for the hill above it");
                    foreach (float cross in new[] { 0.2f, -0.2f, 0.4f })
                        Check(Place((s, r) => 100f + grade * s + cross * r * math.saturate((s - from) / 5f)) == TBarRefusal.None, "TB-35", $"{where} {F(cross * 100f)} % across: the base is refused for the hill above it");
                }
            Check(Place((s, r) => 100f) == TBarRefusal.None, "TB-35", "a base on flat ground is refused");
            Check(Place((s, r) => 100f + 0.6f * math.max(0f, s)) == TBarRefusal.Grade, "TB-35", $"60 % right behind a level base: {Place((s, r) => 100f + 0.6f * math.max(0f, s))}");
            Check(Place((s, r) => 100f + 0.1f * s + 0.2f * r) == TBarRefusal.Tilt, "TB-35", $"20 % across: {Place((s, r) => 100f + 0.1f * s + 0.2f * r)}");
        }

        /// <summary>A station that is being moved touches the end of the line it leaves, at any distance. Only an end under its stub is a
        /// join, so only then does the ground go unjudged.</summary>
        private static void Tb36MovedFromALine()
        {
            StationDef bas = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base);
            foreach (float yaw in new[] { 0f, 37f, 200f })
            {
                quaternion r = quaternion.RotateY(math.radians(yaw));
                float3 at = new float3(120f, 0f, -80f);
                float2 tip = StationAlign.StubTip(at, r, bas.StubTipLocalZ, bas.StubTipLocalX).xz, inner = StationAlign.StubInner(at, r, bas.StubTipLocalZ, bas.StubTipLocalX).xz;
                bool Joins(params float2[] ends) => StationAlign.JoinsEnd(tip, inner, new List<float2>(ends));
                foreach (float away in new[] { 1.5f, 8f, 50f, 400f })
                    Check(!Joins(tip + away * Dir(yaw + 90f)), "TB-36", $"yaw {yaw:F0}: an end {F(away)} m away counts as joined");
                Check(!Joins(), "TB-36", "no end at all counts as joined");
                for (float along = -6f; along <= 8f; along += 0.5f)   // one answer from the tip to the reach of the join, so the bank rule does not flip
                {
                    bool want = along >= -4f && along <= 3.5f;   // behind: the reach, or 1 m around the inner node
                    if (math.abs(along - 3.5f) > 0.01f && math.abs(along + 4f) > 0.01f)
                        Check(Joins(tip + along * math.normalize(tip - inner)) == want, "TB-36", $"yaw {yaw:F0}: an end {F(along)} m ahead of the tip: joined is not {want}");
                }
                Check(Joins(tip) && Joins(inner) && Joins(tip + 0.9f * Dir(yaw + 90f)), "TB-36", $"yaw {yaw:F0}: an end under the stub does not count");
                Check(Joins(tip + 50f * Dir(yaw), inner), "TB-36", $"yaw {yaw:F0}: the end it leaves hides the end it joins");
            }
        }

        private static float2 Dir(float deg) => new float2(math.sin(math.radians(deg)), math.cos(math.radians(deg)));

        /// <summary>A station that is being moved is measured on the hill without its old pad: the height of the new place and the verdict on a
        /// base are those of the bare hill, wherever the old pad lies, also after many moves.</summary>
        private static void Tb37MovedOffItsPad()
        {
            StationDef top = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Top), bas = SkiCatalog.StationOf(top.LiftTypeIndex, StationRole.Base);
            quaternion ident = quaternion.identity;
            // the terrain with the pad of a station at z = stood (its axis along z), soft edges past its window: the top only cuts, the base also fills
            Func<float, float> Drawn(Func<float, float> hill, StationDef def, float stood, float plane) => Cells(z =>
            {
                float l = z - stood, raw = hill(z);
                if (l < -16f || l > 16f)
                    return raw;
                float past = def == top ? (l < 0f ? 0f : l - TBarRules.TopPadFrontM) : math.abs(l) - 8f;
                float pad = math.lerp(plane, raw, math.saturate(past / 8f));
                return def.FillsPad ? pad : math.min(raw, pad);
            });
            float Height(Func<float, float> terrain, float at) => StationAlign.LevelPlane(top, new float3(0f, 0f, at), ident, p => terrain(p.z));
            float Moved(Func<float, float> terrain, float stood, float at) => StationAlign.LevelPlane(top, new float3(0f, 0f, at), ident,
                p => StationAlign.BareGround(top, new float3(0f, 0f, stood), ident, p, q => terrain(q.z)));

            // the top station, up and down an even hill
            float worst = 0f, worstOld = 0f;
            for (int g = 5; g <= 30; g += 5)
            {
                Func<float, float> hill = z => 100f + g * 0.01f * z;
                Func<float, float> terrain = Drawn(hill, top, 0f, Height(hill, 0f));
                for (float d = -44f; d <= 44f; d += 2f)
                {
                    float want = Height(hill, d);
                    worst = math.max(worst, math.abs(Moved(terrain, 0f, d) - want));
                    worstOld = math.max(worstOld, math.abs(Height(terrain, d) - want));
                }
            }
            Check(worst < 0.02f, "TB-37", $"a moved top station stands {F(worst)} m off the bare hill's height");
            Check(worstOld > 1f, "TB-37", $"the old pad does not show in the terrain of this test: {F(worstOld)} m");
            Report.Add($"a moved top station: {F(worst)} m off, on its old pad {F(worstOld)} m off");

            // moves uphill, also over a sharp crest onto level ground. The line cuts the crest off, so a station near it stands lower, by 2.1 m
            // at most. Past the crest nothing of that is left.
            foreach (float crest in new[] { 1000f, 40f })
            {
                Func<float, float> hill = z => 100f + 0.2f * math.min(z, crest);
                float at = 0f, y = Height(hill, 0f), off = 0f, last = 0f;
                for (int i = 0; i < 16; i++)
                {
                    Func<float, float> terrain = Drawn(hill, top, at, y);
                    y = Moved(terrain, at, at + 6f);
                    at += 6f;
                    last = y - Height(hill, at);
                    Check(last < 0.02f, "TB-37", $"16 moves of 6 m, crest at {F(crest)}, at {F(at)}: {F(last)} m over the bare hill's height");
                    off = math.max(off, -last);
                }
                Check(off < (crest > 200f ? 0.02f : 2.1f) && math.abs(last) < 0.02f, "TB-37", $"16 moves of 6 m, crest at {F(crest)}: up to {F(off)} m too low, {F(last)} m at the end");
                Report.Add($"16 moves of 6 m, crest at {F(crest)}: up to {F(off)} m too low, {F(last)} m at the end");
            }

            // a bottom station: its height and the verdict are those of the bare hill. Its line goes up
            int wrongOld = 0;
            for (int g = 5; g <= 40; g += 5)
                foreach (float d in new[] { -30f, -12f, -6f, 6f, 12f, 20f, 30f })
                {
                    // station-local z runs downhill, d meters uphill
                    Func<float, float> hill = z => 100f - g * 0.01f * z;
                    Func<float, float> terrain = Drawn(hill, bas, 0f, Plane(hill, 0f));
                    float Plane(Func<float, float> on, float up) => StationAlign.LevelPlane(bas, (z, x) => on(z - up));
                    float Bare(float z) => StationAlign.BareGround(bas, float3.zero, ident, new float3(0f, 0f, z), q => terrain(q.z));
                    float y = Plane(Bare, d), bareY = Plane(hill, d);
                    Check(math.abs(y - bareY) < 0.02f, "TB-37", $"{g} %, base moved {F(d)} m: it stands at {F(y)}, on the bare hill at {F(bareY)}");
                    bool want = BaseFits(bas, bareY, (z, x) => hill(z - d)), got = BaseFits(bas, y, (z, x) => Bare(z - d));
                    Check(got == want, "TB-37", $"{g} %, base moved {F(d)} m: may stand {got}, on the bare hill {want}");
                    if (BaseFits(bas, Plane(terrain, d), (z, x) => terrain(z - d)) != want)
                        wrongOld++;
                }
            Check(wrongOld > 0, "TB-37", "the old pad changes no verdict in this test");
            Report.Add($"a moved bottom station: {wrongOld} of 56 verdicts are wrong on the old pad");

            // turned, on a slope across the axis: no seam
            quaternion turned = quaternion.RotateY(math.radians(33f));
            float3 old = new float3(40f, 90f, -25f);
            float Tilted(float3 p) => 100f + 0.17f * p.x - 0.08f * p.z;
            for (float x = -30f; x <= 30f; x += 5f)
                for (float z = -30f; z <= 30f; z += 5f)
                {
                    float3 p = old + new float3(x, 0f, z), l = math.mul(math.conjugate(turned), new float3(x, 0f, z));
                    float got = StationAlign.BareGround(top, old, turned, p, q =>
                    {
                        float3 k = math.mul(math.conjugate(turned), new float3(q.x - old.x, 0f, q.z - old.z));
                        return math.abs(k.x) <= 19.5f && math.abs(k.z) <= 19.5f ? old.y : Tilted(q);
                    });
                    Check(math.abs(got - Tilted(p)) < 0.01f, "TB-37", $"turned pad, {F(l.x)} across and {F(l.z)} along: {F(got)}, expected {F(Tilted(p))}");
                }
        }

        /// <summary>The top station's height depends on the place alone and changes little from one meter to the next. The hill is one measured
        /// in the game, with a tilt of 5 % across it: there a few centimeters of rope decided between two heights 2 m apart, and the pad the
        /// station came from decided about those centimeters.</summary>
        private static void Tb38OneHeightPerPlace()
        {
            StationDef top = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Top);
            quaternion ident = quaternion.identity;
            var site = new[]
            {
                new float2(1860f, 672.3f), new float2(1880f, 676.8f), new float2(1890f, 678.9f), new float2(1895f, 680f), new float2(1900f, 681f), new float2(1905f, 682f),
                new float2(1910f, 683f), new float2(1915f, 683.9f), new float2(1920f, 684.8f), new float2(1960f, 692.4f),
            };
            float Along(float z)
            {
                int i = 1;
                while (i < site.Length - 1 && z > site[i].x)
                    i++;
                return math.lerp(site[i - 1].y, site[i].y, (z - site[i - 1].x) / (site[i].x - site[i - 1].x));
            }
            float At(Func<float3, float> ground, float z) => StationAlign.LevelPlane(top, new float3(0f, 0f, z), ident, ground);
            Func<float, float> cells = Cells(Along, 1f);
            float steepest = 0f, worst = 0f, worstLine = 0f, deepest = 0f;
            foreach (float tilt in new[] { -0.10f, -0.05f, 0f, 0.02f, 0.05f, 0.06f, 0.08f, 0.10f })
            {
                Func<float3, float> hill = p => cells(p.z) + tilt * p.x;
                float before = float.NaN;
                for (float z = 1896f; z <= 1940f; z += 0.25f)
                {
                    float y = At(hill, z);
                    deepest = math.max(deepest, hill(new float3(0f, 0f, z)) - y);
                    if (math.isfinite(before))
                        steepest = math.max(steepest, math.abs(y - before) / 0.25f);
                    before = y;
                }
                // picked up at one place and moved to another
                for (float stood = 1902f; stood <= 1916f; stood += 2f)
                {
                    float plane = At(hill, stood);
                    Func<float3, float> drawn = p =>
                    {
                        float l = p.z - stood, raw = hill(p);
                        return l < -16f || l > 13.5f ? raw : math.min(raw, math.lerp(plane, raw, math.saturate((l - TBarRules.TopPadFrontM) / 8f)));
                    };
                    for (float z = 1898f; z <= 1930f; z += 1f)
                    {
                        worst = math.max(worst, math.abs(At(p => StationAlign.BareGround(top, new float3(0f, plane, stood), ident, p, drawn, hill), z) - At(hill, z)));
                        worstLine = math.max(worstLine, math.abs(At(p => StationAlign.BareGround(top, new float3(0f, plane, stood), ident, p, drawn), z) - At(hill, z)));
                    }
                }
            }
            Check(worst < 0.005f, "TB-38", $"a moved station stands {F(worst)} m off a new one at the same place");
            Check(worstLine < 0.5f, "TB-38", $"without the base map a moved station stands {F(worstLine)} m off a new one");
            Check(steepest < 0.35f, "TB-38", $"the height changes by {F(steepest)} m per meter on a hill of 20 %");
            Check(deepest < 1.6f, "TB-38", $"the station stands {F(deepest)} m under the hill at its wheel");
            Report.Add($"one height per place: at most {F(steepest)} m per meter, {F(deepest)} m under the hill, moved {F(worst)} m off (straight line {F(worstLine)} m)");

            // over the edge of a hilltop: the station must go down there, and it does so without a jump
            foreach (float below in new[] { 0.08f, 0.10f, 0.12f, 0.15f, 0.18f, 0.20f, 0.23f, 0.30f })
                foreach (float round in new[] { 0.5f, 4f, 8f, 16f })
                {
                    float Edge(float z)
                    {
                        float u = math.clamp(z + round, 0f, 2f * round);
                        return 100f + (z < -round ? below * (z + round) : 0f) + below * u - below * u * u / (4f * round);
                    }
                    Func<float, float> drawn = Cells(Edge, 0.7f);
                    float High(float z) => At(p => drawn(p.z), z);
                    float jump = 0f, most = 0f, down = 0f, last = High(-8f);
                    for (float z = -7.98f; z <= 40f; z += 0.02f)
                    {
                        float y = High(z);
                        jump = math.max(jump, math.abs(y - last));
                        down = math.max(down, last - y);
                        most = math.max(most, drawn(z) - y);
                        last = y;
                    }
                    Check(jump < 0.4f, "TB-38", $"a hilltop behind {below * 100f:F0} %, rounded over {F(round)} m: {F(jump)} m in 2 cm");
                    Check(math.abs(High(40f) - drawn(40f)) < 0.02f, "TB-38", $"a hilltop behind {below * 100f:F0} %: far behind the edge the station stands on the ground");
                    Report.Add($"a hilltop behind {below * 100f:F0} %, rounded over {F(round)} m: at most {F(most)} m under the hill, {F(jump)} m in 2 cm");
                }
        }

        // the even hill of the game on which every base was refused: world z and height
        private static readonly float2[] s_EvenHill =
        {
            new float2(1550f, 592f), new float2(1600f, 603.6f), new float2(1650f, 615.8f), new float2(1700f, 630.4f), new float2(1750f, 645f), new float2(1800f, 659.8f),
            new float2(1850f, 673.3f), new float2(1900f, 685.6f), new float2(1950f, 696.5f), new float2(2050f, 716.5f),
        };

        /// <summary>A base stands on every even slope up to 31 % (30 % with 12 % across the line), drawn from either end and placed by hand first. The
        /// bars reach the riders from the station on: the ropes are judged as they hang, from the station's anchor. On a hill that refuses every
        /// line, too steep or tilted 20 % and more to the side, the base cannot be placed either, and for the same reason.</summary>
        private static void Tb39BaseOnEvenSlopes()
        {
            StationDef top = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Top), bas = SkiCatalog.StationOf(top.LiftTypeIndex, StationRole.Base);
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For("tbar");
            var planner = new LiftTowerPlanner();
            TBarRefusal Line(Hill raw, float length, bool baseIsB, bool baseStands, out float min, out float max, out LiftTowerPlan plan, float reachToM = float.MaxValue)
            {
                float yBase = BasePlane(raw), yTop = StationAlign.LevelPlane(top, (z, x) => raw(length + z - top.StubTipLocalZ, x));
                // a base that stands has its pad in the terrain, whole cells of 3.5 m
                Hill terrain = raw;
                if (baseStands)
                    terrain = (s, r) => Cells(z => z < 60f ? LiftLineInput.PadGround(raw(z, r), math.max(0f, z), bas, yBase) : raw(z, r))(s);
                float3 low = new float3(0f, terrain(0f, 0f), 0f), high = new float3(0f, terrain(length, 0f), length);
                LiftLineEdit edit = baseIsB
                    ? new LiftLineEdit(c, high, low, yTop + 3.4f, yBase + 3.4f) { AnchorRunA = top.RopeAnchorRunM, AnchorRunB = bas.RopeAnchorRunM, BaseIsB = true }
                    : new LiftLineEdit(c, low, high, yBase + 3.4f, yTop + 3.4f) { AnchorRunA = bas.RopeAnchorRunM, AnchorRunB = top.RopeAnchorRunM, BaseIsB = false };
                StationDef open = baseStands ? null : bas, openA = baseIsB ? top : open, openB = baseIsB ? open : top;
                float yA = baseIsB ? yTop : yBase, yB = baseIsB ? yBase : yTop;
                LiftTerrainSampler at = LiftLineInput.PadSampler((s, l) => { float3 p = edit.PointAt(s, l); return terrain(p.z, p.x); }, length, false, openA, yA, openB, yB);
                plan = edit.Replan(at, LiftLineInput.PadSampler((s, l) => { float3 p = edit.PointFromB(s, l); return terrain(p.z, p.x); }, length, true, openA, yA, openB, yB));
                Reach(plan, (s, r) => baseIsB ? at(length - s, -r) : at(s, r), out min, out max, reachToM, baseIsB);
                return LiftLineInput.TBarLine(plan, baseIsB, false, at, false, null);
            }

            foreach (float cross in new[] { 0f, 0.05f, -0.05f, 0.08f, -0.08f, 0.12f, -0.12f, 0.2f, -0.2f, 0.4f })
            {
                bool tilted = math.abs(cross) > TBarRules.MaxTilt;
                int last = tilted ? -1 : math.abs(cross) > 0.1f ? 30 : 31;
                float lowest = float.MaxValue, highest = float.MinValue;
                string placed = "";
                for (int g = 0; g <= 60; g++)
                {
                    float grade = g * 0.01f;
                    Hill raw = (s, r) => 100f + grade * s + cross * r;
                    float y = BasePlane(raw);
                    TBarRefusal place = LiftLineInput.TBarBaseRefusal(bas, y, (z, x) => raw(bas.StubTipLocalZ - z, -x), planner);
                    bool fits = place == TBarRefusal.None;
                    placed += fits ? "." : "x";
                    Check(fits || g > last, "TB-39", $"{g} % and {F(cross * 100f)} % across: the base cannot be placed");
                    Check(!fits || g < 40 && !tilted, "TB-39", $"{g} % and {F(cross * 100f)} % across: the base may stand");
                    Check(g > last || y >= raw(-8f, 0f) - 0.05f && y <= raw(0f, 0f) + 1e-3f && raw(8f, 0f) - y <= math.max(TBarRules.BaseBankM, 8f * grade) + (g < 29 ? 0.05f : 0.55f), "TB-39",
                        $"{g} %: the base stands {F(y - raw(-8f, 0f))} m over the ground at its wheel");
                    if (g > last && g < 40 && !tilted)
                        continue;
                    foreach (float length in g % 5 == 0 ? new[] { 120f, 241f, 300f, 452f } : new[] { 300f })
                        foreach ((bool baseIsB, bool stands) in new[] { (false, false), (true, false), (false, true), (true, true) })
                        {
                            TBarRefusal got = Line(raw, length, baseIsB, stands, out float min, out float max, out LiftTowerPlan plan);
                            string line = $"{g} % and {F(cross * 100f)} % across, {F(length)} m{(baseIsB ? ", drawn from the top" : "")}{(stands ? ", the base stands" : "")}";
                            if (g >= 40 || tilted)
                            {
                                // past MaxGrade the slope is named, not the station
                                Check(got == (g < 40 || g == 45 ? got : g < 45 ? TBarRefusal.BaseEdge : TBarRefusal.Grade) && got != TBarRefusal.None, "TB-39", $"{line}: {got}");
                                // at 45 %, and where a tilted hill is also too steep, the cells of the terrain decide which of two true reasons comes first
                                Check(tilted ? g > 30 || place == TBarRefusal.Tilt : got == place || g == 45, "TB-39", $"{line}: {got}, but the placement says {place}");
                                continue;
                            }
                            // Right for a player, and not about the base: a top station only cuts, down to the lowest ground across its track. With 12 %
                            // across a line without any climb, the lane on the uphill side drops 0.5 m into that cut (5 %) while the bars still pull.
                            if (g == 0 && cross > 0.1f && got == TBarRefusal.Downhill)
                            {
                                float drop = raw(length, TBarRules.HalfGaugeM) - StationAlign.LevelPlane(top, (z, x) => raw(length + z - top.StubTipLocalZ, x));
                                Check(drop > 0.49f && drop < 0.51f, "TB-39", $"{line}: {got}, the lane drops {F(drop)} m at the top");
                                continue;
                            }
                            Check(got == TBarRefusal.None && plan.Sound, "TB-39", $"{line}: {got}, {plan.Verdict}, towers {Towers(plan)}");
                            // the planner lets the rope pass 0.10 m lower before the top (FloorTol)
                            Check(min >= TBarRules.RideReachMinM - 0.1f - ReachTolM && max <= TBarRules.MaxReachM, "TB-39", $"{line}: reach {F(min)} to {F(max)}, towers {Towers(plan)}");
                            Line(raw, length, baseIsB, stands, out float nearMin, out float nearMax, out _, 40f);
                            // the drawn edge of a standing pad lies up to a cell beside the planner's sample: 2 cm more
                            Check(Holds(nearMin + (stands ? 0.02f : 0f), nearMax), "TB-39", $"{line}: reach {F(nearMin)} to {F(nearMax)} beside the base, towers {Towers(plan)}");
                            lowest = math.min(lowest, min);
                            highest = math.max(highest, max);
                        }
                }
                Report.Add($"even slopes 0 to 60 %, {F(cross * 100f)} % across, base by hand (x = refused): {placed}{(tilted ? "" : $", reach to {last} %: {F(lowest)} to {F(highest)}")}");
            }

            float Site(float z)
            {
                int i = 1;
                while (i < s_EvenHill.Length - 1 && z > s_EvenHill[i].x)
                    i++;
                return math.lerp(s_EvenHill[i - 1].y, s_EvenHill[i].y, (z - s_EvenHill[i - 1].x) / (s_EvenHill[i].x - s_EvenHill[i - 1].x));
            }
            foreach ((float from, float to) in new[] { (1650f, 1950f), (1700f, 1950f), (1700f, 2000f), (1600f, 1950f), (1620f, 1900f) })
                foreach (bool baseIsB in new[] { false, true })
                    foreach (bool stands in new[] { false, true })
                    {
                        TBarRefusal got = Line((s, r) => Site(from + s), to - from, baseIsB, stands, out float min, out float max, out LiftTowerPlan plan);
                        Check(got == TBarRefusal.None && plan.Sound && Holds(min, max), "TB-39",
                            $"z {from:F0} to {to:F0}{(baseIsB ? ", drawn from the top" : "")}{(stands ? ", the base stands" : "")}: {got}, {plan.Verdict}, reach {F(min)} to {F(max)}, towers {Towers(plan)}");
                        if (!baseIsB && !stands)
                            Report.Add($"z {from:F0} to {to:F0}: the base stands at {F(BasePlane((s, r) => Site(from + s)))}, reach {F(min)} to {F(max)}, towers {Towers(plan)}");
                    }
        }

        /// <summary>Guests on foot reach the line at a base that stands half on built-up ground: from a door anywhere below or beside it the boot
        /// walk finds a way that is no steeper than BootWalkRules.MaxGrade, and everyone in the corral stands on ground no steeper than that.</summary>
        private static void Tb40WalkToTheBase()
        {
            StationDef bas = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base);
            float side = SkiLiftDayRules.LineSideM("tbar"), lane = SkiLiftDayRules.TBarLaneXM;
            // the plan of the station: x to the right of the line, y uphill from the wheel
            var boxes = new[] { new WalkBox(float2.zero, new float2(1f, 0f), new float2(0f, 1f), new float2(8f + BootWalkRules.ObstacleMarginM)) };
            var circles = new WalkCircle[0];
            var pts = new float2[64];
            // the ground at the foot of the station, m from the wheel uphill: even slopes, then hills that fall away behind the wheel or the lot front
            var hills = new List<(int Up, int Down, float Edge)>();
            foreach (int g in new[] { 0, 10, 20, 24, 30, 31 })
                hills.Add((g, g, 0f));
            foreach (int up in new[] { 0, 10, 20, 30 })
                foreach (int down in new[] { 40, 50, 60, 70 })
                    foreach (float edge in new[] { 0f, -8f })
                        hills.Add((up, down, edge));
            int refused = 0;
            foreach (float cross in new[] { 0f, 0.08f, -0.08f })
                foreach ((int g, int down, float edge) in hills)
                {
                    // s = 0 at the stub tip, 8 m uphill from the wheel
                    Hill raw = (s, r) => 100f + (s + 8f > edge ? g : down) * 0.01f * (s + 8f - edge) + cross * r;
                    float y = BasePlane(raw);
                    bool fits = BaseFits(bas, y, (z, x) => raw(bas.StubTipLocalZ - z, -x));
                    string hillName = $"{g} % uphill, {down} % downhill from {F(edge)} m, {F(cross * 100f)} % across";
                    Check(fits || g != down, "TB-40", $"{hillName}: the base cannot be placed");
                    float bank = (y - raw(-16f - TBarRules.BaseFillEdgeM, 0f)) / TBarRules.BaseFillEdgeM;
                    Check(bank <= TBarRules.MaxFillGrade + 1e-3f || y <= raw(-16f, 0f) + 1e-3f, "TB-40", $"{hillName}: the built bank has {F(bank * 100f)} %");
                    if (!fits)
                    {
                        refused++;
                        continue;
                    }
                    float Cell(float2 i)
                    {
                        float2 p = (i + 0.5f) * TBarRules.TerrainCellM;
                        float hill = raw(p.y - 8f, p.x), past = math.length(math.max(math.abs(p) - 8f, 0f));
                        return math.lerp(y, hill, math.saturate(past / (hill > y ? TBarRules.BaseCutEdgeM : TBarRules.BaseFillEdgeM)));
                    }
                    float Drawn(float2 p)
                    {
                        float2 at = p / TBarRules.TerrainCellM - 0.5f, i = math.floor(at), t = at - i;
                        return math.lerp(math.lerp(Cell(i), Cell(i + new float2(1f, 0f)), t.x), math.lerp(Cell(i + new float2(0f, 1f)), Cell(i + 1f), t.x), t.y);
                    }
                    bool Steep(float2 a, float2 b)
                    {
                        int n = BootWalkRules.SampleCount(a, b);
                        float before = Drawn(a);
                        for (int i = 1; i < n; i++)
                        {
                            float h = Drawn(math.lerp(a, b, i / (float)(n - 1)));
                            if (BootWalkRules.Grade(before, h, math.distance(a, b) / (n - 1)) > BootWalkRules.MaxGrade)
                                return true;
                            before = h;
                        }
                        return false;
                    }
                    var load = new float2(lane, 0f);
                    float2 approach = load + BootWalkRules.ApproachLocal(side), back = new float2(0f, -2f);
                    while (BootWalkRules.InBox(approach, boxes[0]))
                        approach += back;
                    int straight = 0, ways = 0;
                    foreach (float away in new[] { 30f, 45f, 60f, 90f })
                        for (int deg = 90; deg <= 270; deg += 10)   // from beside the line, all around the downhill side
                        {
                            float2 door = approach + away * new float2(math.sin(math.radians(deg)), math.cos(math.radians(deg)));
                            WalkRoute way = BootWalkRules.PlanRoute(door, approach, boxes, 1, circles, 0, Steep, pts, out int _, out float length);
                            Check(way == WalkRoute.Straight || way == WalkRoute.Detour, "TB-40", $"{hillName}, a door {F(away)} m off at {deg}: {way}");
                            ways++;
                            straight += way == WalkRoute.Straight ? 1 : 0;
                        }
                    float steepest = 0f;
                    for (int slot = 0; slot < SkiLiftDayRules.VisibleSlots; slot++)
                    {
                        float2 at = load + SkiLiftDayRules.CorralSlot(slot, side, out _);
                        steepest = math.max(steepest, math.abs(Drawn(at + new float2(0f, 0.5f)) - Drawn(at - new float2(0f, 0.5f))));
                    }
                    Check(steepest <= BootWalkRules.MaxGrade, "TB-40", $"{hillName}: a guest in line stands on {F(steepest * 100f)} %");
                    Report.Add($"on foot to a base, {hillName}: it stands {F(y - 100f)} m over the edge, {straight} of {ways} ways are straight, a guest in line stands on at most {F(steepest * 100f)} %");
                }
            Check(TBarRules.MaxFillGrade <= BootWalkRules.MaxGrade, "TB-40", "the built bank may be steeper than the boot walk takes");
            Check(refused > 0, "TB-40", "no hill of this test is refused");
            // 20 % uphill and 50 % downhill: at the wheel's height the bank would have 107 %. The base stands lower, and there no rope leaves it
            Hill falls = (s, r) => 100f + (s > -8f ? 0.2f : 0.5f) * (s + 8f);
            Check(math.abs(BasePlane(falls) - 98.1f) < 1e-3f && !BaseFits(bas, 98.1f, (z, x) => falls(bas.StubTipLocalZ - z, -x)), "TB-40",
                  $"20 % uphill and 50 % downhill: the base stands at {F(BasePlane(falls))} or may be placed");
            Report.Add($"{refused} of {3 * hills.Count} hills at the base are refused");
        }

        /// <summary>The object tool stands the held base at the drawn ground at its lot front plus the prefab's offset. The offset settles exactly on
        /// StationAlign.LevelPlane, follows the mouse, and unknown ground changes nothing. The base's pad may fill, the prefab still only cuts.</summary>
        private static void Tb41HeldHeight()
        {
            StationDef bas = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base);
            foreach (float vanilla in new[] { 0f, 0.15f })
                foreach (int g in new[] { 0, 10, 24, 31 })
                {
                    float Hill(float up) => 100f + g * 0.01f * up;
                    float Plane(float up) => StationAlign.LevelPlane(bas, (z, x) => Hill(up - z));
                    float Front(float up) => Hill(up - bas.FrontLocalZ);
                    float offset = vanilla;
                    int frames = 0;
                    for (; frames < 60 && offset != vanilla + (Plane(0f) - Front(0f)); frames++)
                        offset = StationAlign.HeldOffset(vanilla, Plane(0f), Front(0f), offset);
                    Check(frames <= 10 && math.abs(Front(0f) + offset - vanilla - Plane(0f)) < 1e-3f, "TB-41", $"{g} %: after {frames} frames the base stands {F(Front(0f) + offset - vanilla - Plane(0f))} m off");
                    // on an even slope the offset is the same everywhere, so a moving mouse shows no lag
                    for (float up = 0f; up < 60f; up += 3f)
                    {
                        offset = StationAlign.HeldOffset(vanilla, Plane(up), Front(up), offset);
                        Check(math.abs(Front(up) + offset - vanilla - Plane(up)) < 0.03f, "TB-41", $"{g} %, {F(up)} m on: {F(Front(up) + offset - vanilla - Plane(up))} m off");
                    }
                    Check(StationAlign.HeldOffset(vanilla, float.NaN, 100f, offset) == offset && StationAlign.HeldOffset(vanilla, 100f, float.NaN, offset) == offset, "TB-41", "unknown ground moves the base");
                }
            float3 inLot = StationAlign.LevelInLot(new float3(-10.475f, -10.475f, -6f), -8f);
            Check(inLot.Equals(new float3(-8f, -8f, -6f)), "TB-41", $"the level part ends at {F(inLot.x)}, {F(inLot.y)} and {F(inLot.z)}");
            // open or not, the placer reads the base's data as a pad, and the lot's window stays the same
            Check(StationAlign.TerrainKindOf(false, false) == StationAlign.StationTerrainKind.Pad && StationAlign.TerrainKindOf(true, false) == StationAlign.StationTerrainKind.Pad,
                  "TB-41", "a base with an open fill is no pad");
        }

        private static void Tb29Counted()
        {
            Hill hill = (s, r) => Even(s, 600f, 0.1f, 14f);
            LiftTowerPlan plan = PlanOf(hill, 600f, out LiftTerrainSampler ground);
            Check(LiftLineInput.TBarLine(plan, false, true, ground, false, null, 590f) == TBarRefusal.None, "TB-29", "600 m on a built line of 590 m");
            Check(LiftLineInput.TBarLine(plan, false, true, ground, false, null, 610f) == TBarRefusal.TooLong, "TB-29", "600 m on a built line of 610 m is over 1,200 m");
            Check(TBarRules.RoadOnTrack(100f, 100f, 100.5f, 100f) && TBarRules.RoadOnTrack(105f, 100f, 109f, 100f), "TB-29", "a road on the ground and a low bridge stand in the way");
            Check(!TBarRules.RoadOnTrack(107.5f, 100f, 109f, 100f), "TB-29", "riders ski under a high bridge");
        }

        private struct WorldGround : ITBarGround
        {
            public Func<float3, float> Map;
            public float Lift;
            public float HeightAt(float2 xz) => Map(new float3(xz.x, 0f, xz.y)) + Lift;
        }

        /// <summary>One lift on one hill, planned four times: with both stations to come, with the base standing, with the top standing, and with both.
        /// A standing station's pad is in the terrain as the game draws it, in cells of 3.5 m and steps of 0.0625 m, or it is not drawn yet. The
        /// answer must stay the same, also where the game's pad is a little different from TBarRules (<c>off</c>).</summary>
        private static void Tb42PlanStandPlan()
        {
            StationDef bas = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base), top = SkiCatalog.StationOf(bas.LiftTypeIndex, StationRole.Top);
            LiftTowerPlanConstants c = LiftTowerPlanConstants.For("tbar");
            var planner = new LiftTowerPlanner();
            const float ShippedLevelM = 2.475f;   // the prefab levels the line side this far past the lot (TBarStationPadSystem takes it back)
            float Step(float h) => math.round(h * 16f) / 16f;
            Func<float3, float> Map(Func<float2, float> height)   // the height map: one height per cell, straight between the centers
            {
                var seen = new Dictionary<int2, float>();
                float Cell(int2 i)
                {
                    if (!seen.TryGetValue(i, out float h))
                        seen[i] = h = Step(height(((float2)i + 0.5f) * 3.5f));
                    return h;
                }
                return p =>
                {
                    float2 at = p.xz / 3.5f - 0.5f, f = math.floor(at), t = at - f;
                    var i = (int2)f;
                    return math.lerp(math.lerp(Cell(i), Cell(i + new int2(1, 0)), t.x), math.lerp(Cell(i + new int2(0, 1)), Cell(i + 1), t.x), t.y);
                };
            }
            // the pads as read in the game: what a base leaves of a cell at local x and z, then a top
            float BasePad(float raw, float y, float3 l, float off)
            {
                float x = math.max(math.abs(l.x) - 8f, 0f);
                if (math.cmax(math.abs(l.xz)) > 16f)
                    return raw;
                float level = 8f + (raw > y || off != ShippedLevelM ? off : 0f), edge = (raw > y ? 6.5f : 7f) - (off != ShippedLevelM ? off : 0f);
                return math.lerp(y, raw, math.saturate(math.length(new float2(x, math.max(math.abs(l.z) - level, 0f))) / edge));
            }
            float TopPad(float raw, float y, float3 l)
            {
                float past = math.max(math.abs(l.x) - 6.5f, l.z - TBarRules.TopPadFrontM);
                return l.z < -16f || past >= 8f ? raw : math.min(raw, math.lerp(y, raw, math.saturate(past / 8f)));
            }
            int plans = 0, shipped = 0;
            float worst = float.MaxValue, reachMin = float.MaxValue;
            string lowAt = "";
            float[] zoneMin = { 9f, 9f, 9f }, zoneMax = new float[3];
            var bad = new SortedDictionary<string, int>();
            for (int g = 2; g <= 31; g += g < 20 ? 3 : 1)
                foreach (float cross in new[] { 0f, 0.08f, -0.08f })
                    foreach (float yaw in new[] { 0f, 90f, 200f, 33f })
                        foreach (float length in new[] { 100f, 162f, 192f, 300f })
                        {
                            quaternion r = quaternion.RotateY(math.radians(yaw)), back = math.conjugate(r), rTop = math.mul(r, quaternion.RotateY(math.PI));
                            float3 at = new float3(-500f + 0.37f * g, 0f, 1799.9f + 0.61f * g), atTop = at + math.mul(r, new float3(0f, 0f, -length - 16f));
                            float Hill(float2 p)
                            {
                                float3 l = math.mul(back, new float3(p.x, 0f, p.y) - at);
                                return 600f - 0.01f * g * l.z + cross * l.x;
                            }
                            Func<float3, float> hill = Map(Hill);
                            float yBase = StationAlign.LevelPlane(bas, at, r, hill), yTop = StationAlign.LevelPlane(top, atTop, rTop, hill);
                            string where = $"{g} %, {F(cross * 100f)} % across, {F(length)} m, yaw {yaw:F0}";
                            Check(BaseFits(bas, yBase, (z, x) => hill(at + math.mul(r, new float3(x, 0f, z))), planner, at, r), "TB-42", $"{where}: the base cannot be placed");
                            foreach (float off in new[] { 0f, 0.25f, -0.25f, ShippedLevelM })
                                foreach ((bool baseStands, bool topStands) in new[] { (false, false), (true, false), (false, true), (true, true) })
                                    foreach (bool drawn in new[] { true, false })
                                        foreach (bool baseIsB in new[] { false, true })
                                        {
                                            if (off == ShippedLevelM && (g != 28 || cross != 0f || topStands))
                                                continue;
                                            if (off != 0f && (!drawn || !baseStands) || !drawn && !baseStands && !topStands)
                                                continue;
                                            Func<float3, float> ground = !drawn ? hill : Map(p =>
                                            {
                                                float3 q = new float3(p.x, 0f, p.y);
                                                float h = Step(Hill(p));
                                                if (baseStands)
                                                    h = BasePad(h, yBase, math.mul(back, q - at), off);
                                                return topStands ? TopPad(h, yTop, math.mul(math.conjugate(rTop), q - atTop)) : h;
                                            });
                                            StationDef openBase = !baseStands || LiftLineInput.PadPending(bas, new float3(at.x, yBase, at.z), r, ground) ? bas : null;
                                            StationDef openTop = !topStands || LiftLineInput.PadPending(top, new float3(atTop.x, yTop, atTop.z), rTop, ground) ? top : null;
                                            Check(!baseStands || !drawn || openBase == null, "TB-42", $"{where}: the drawn pad of the base does not count");
                                            Check(!topStands || !drawn || openTop == null, "TB-42", $"{where}: the drawn pad of the top does not count");
                                            float3 a = StationAlign.StubTip(at, r, bas.StubTipLocalZ, bas.StubTipLocalX), b = StationAlign.StubTip(atTop, rTop, top.StubTipLocalZ, top.StubTipLocalX);
                                            a.y = ground(a);
                                            b.y = ground(b);
                                            LiftLineEdit edit = baseIsB
                                                ? new LiftLineEdit(c, b, a, yTop + top.RopeAnchorLocalY, yBase + bas.RopeAnchorLocalY, planner: planner) { AnchorRunA = top.RopeAnchorRunM, AnchorRunB = bas.RopeAnchorRunM, BaseIsB = true }
                                                : new LiftLineEdit(c, a, b, yBase + bas.RopeAnchorLocalY, yTop + top.RopeAnchorLocalY, planner: planner) { AnchorRunA = bas.RopeAnchorRunM, AnchorRunB = top.RopeAnchorRunM, BaseIsB = false };
                                            StationDef endA = baseIsB ? openTop : openBase, endB = baseIsB ? openBase : openTop;
                                            float yA = baseIsB ? yTop : yBase, yB = baseIsB ? yBase : yTop;
                                            LiftTerrainSampler from = LiftLineInput.PadSampler(ground, edit, false, endA, yA, endB, yB);
                                            LiftTowerPlan plan = edit.Replan(from, LiftLineInput.PadSampler(ground, edit, true, endA, yA, endB, yB));
                                            TBarRefusal got = LiftLineInput.TBarLine(plan, baseIsB, false, from, false, null);
                                            if (off == ShippedLevelM)
                                            {
                                                shipped += got == TBarRefusal.BaseEdge ? 1 : 0;
                                                continue;
                                            }
                                            plans++;
                                            worst = math.min(worst, plan.MinFloorMarginM);
                                            if (baseStands && topStands && drawn && !baseIsB)
                                            {
                                                // the feet on the drawn ground, with the track on it and the most snow that the planner counts
                                                float2 dir = math.mul(r, new float3(0f, 0f, -1f)).xz;
                                                for (float s = 0f; s <= length - 1f; s += 0.5f)
                                                {
                                                    int span = 0;
                                                    while (s > plan.Nodes[span + 1].AlongM)
                                                        span++;
                                                    float3 rope = edit.PointAt(s, TBarRules.HalfGaugeM);
                                                    rope.y = plan.RopeAt(span, s);
                                                    var snow = new WorldGround { Map = ground, Lift = TBarRules.TrackMidLiftM + TBarRules.WinterLift(math.min(s, length - s)) };
                                                    var bare = new WorldGround { Map = ground, Lift = TBarRules.TrackMidLiftM };
                                                    float low = TBarRules.RawReach(ref snow, rope, dir), high = TBarRules.RawReach(ref bare, rope, dir);
                                                    if (low < reachMin) { reachMin = low; lowAt = $"{where}, off {F(off)}, {F(s)} m from the base, towers {Towers(plan)}"; }
                                                    int zone = s < 16f ? 0 : s > length - 16f ? 2 : 1;
                                                    zoneMin[zone] = math.min(zoneMin[zone], low);
                                                    zoneMax[zone] = math.max(zoneMax[zone], high);
                                                }
                                            }
                                            string what = $"{(baseStands ? "base stands" : "")}{(topStands ? " top stands" : "")}{(drawn ? "" : ", not drawn")}, off {F(off)}{(baseIsB ? ", from the top" : "")}";
                                            if (!Check(got == TBarRefusal.None && plan.Sound, "TB-42", $"{where}, {what}: {got}, {plan.Verdict}, margin {F(plan.MinFloorMarginM)}, towers {Towers(plan)}"))
                                                bad[$"{g} % {what} {got}"] = bad.TryGetValue($"{g} % {what} {got}", out int n) ? n + 1 : 1;
                                        }
                        }
            Check(shipped > 0, "TB-42", "with the prefab's own level part no line is refused");
            Check(reachMin >= TBarRules.RestReachM - 0.1f && math.cmax(new float3(zoneMax[0], zoneMax[1], zoneMax[2])) <= TBarRules.MaxReachM + 0.05f, "TB-42", $"on the drawn ground the bars want {F(reachMin)} m: {lowAt}");
            Report.Add($"plan, stand, plan again: {plans} plans, smallest floor margin {F(worst)}; {shipped} of 32 refused at 28 % with the prefab's own level part");
            Report.Add($"on the drawn ground: reach {F(zoneMin[0])} to {F(zoneMax[0])} in the first 16 m, {F(zoneMin[1])} to {F(zoneMax[1])} between, {F(zoneMin[2])} to {F(zoneMax[2])} in the last 16 m; shortest: {lowAt}");
            foreach (KeyValuePair<string, int> b in bad)
                Report.Add($"plan, stand, plan again REFUSED {b.Key}: {b.Value}");
        }

        /// <summary>A T-bar can leave a base that stands here.</summary>
        private static bool BaseFits(StationDef bas, float y, Func<float, float, float> groundAt, LiftTowerPlanner planner = null, float3 at = default, quaternion? rotation = null) =>
            LiftLineInput.TBarBaseRefusal(bas, y, groundAt, planner, at, rotation) == TBarRefusal.None;

        /// <summary>The height of a base whose stub tip is at s 0 of <paramref name="raw"/> (StationAlign.LevelPlane).</summary>
        private static float BasePlane(Hill raw)
        {
            StationDef bas = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base);
            return StationAlign.LevelPlane(bas, (z, x) => raw(bas.StubTipLocalZ - z, -x));
        }

        /// <summary>A bottom station on a hill. It cuts into the hill, so it leaves a bank that is steeper than the hill. Where the rope cannot
        /// follow that bank, the refusal names the station, not the slope.</summary>
        private static void Tb30BaseOnHill()
        {
            StationDef bas = SkiCatalog.StationOf(SkiCatalog.LiftById("tbar").Index, StationRole.Base);
            const float length = 330f;
            TBarRefusal Of(Hill raw, bool baseIsB, out float plane)
            {
                float y = plane = BasePlane(raw);
                Hill cut = (s, r) => LiftLineInput.PadGround(raw(s, r), s, bas, y);
                LiftTowerPlan plan = PlanOf(cut, length, out LiftTerrainSampler ground, baseIsB);
                return LiftLineInput.TBarLine(plan, baseIsB, false, ground, false, null);
            }
            // the ground of the first line drawn in the game: 24 % at the base, at most 31 % on the way, 12 % and then level at the top
            Hill site = (s, r) => 608.95f + (s < 60f ? 0.24f * s : s < 160f ? 14.4f + 0.29f * (s - 60f) : 43.4f + 0.24f * (math.min(s, 316f) - 160f));
            foreach (bool baseIsB in new[] { false, true })
            {
                Check(Of(site, baseIsB, out float plane) == TBarRefusal.None, "TB-30", $"24 % at the base{(baseIsB ? ", drawn from the top" : "")}: {Of(site, baseIsB, out plane)}, the station {F(608.95f - plane)} m under the line's end");
                Check(Of((s, r) => 100f + 0.40f * math.min(s, length - 14f), baseIsB, out plane) == TBarRefusal.BaseEdge, "TB-30", "40 % at the base: the rope over the bank does not fit");
                Check(Of((s, r) => Even(s, length, 0.31f, 14f), baseIsB, out plane) == TBarRefusal.None, "TB-30", "31 % that begins past a level base");
                Check(Of((s, r) => Even(s, length, 0.5f, 14f), baseIsB, out plane) == TBarRefusal.Grade, "TB-30", "50 % stays the slope's refusal");
                foreach (float grade in new[] { 0.05f, 0.10f, 0.15f, 0.23f, 0.30f })
                    Check(Of((s, r) => 100f + grade * math.min(s, length - 14f), baseIsB, out plane) == TBarRefusal.None, "TB-30", $"{grade * 100f:F0} % at the base: {Of((s, r) => 100f + grade * math.min(s, length - 14f), baseIsB, out plane)}");
            }
        }

        /// <summary>The bars that the game hangs on planned lines. It rounds down in each span (EvenSpacingCount), and the planner's spans are 45 to
        /// 50 m, so 10.9 is the spacing whose average is the design pitch of 15 m: one step smaller or larger misses it by a bar a span.</summary>
        private static void Tb31Pitch()
        {
            LiftTypeDef tbar = SkiCatalog.LiftById("tbar");
            var plans = new List<LiftTowerPlan>();
            foreach (float grade in new[] { 0.08f, 0.15f, 0.22f, 0.30f })
                for (float length = 150f; length <= 1200f; length += 43.7f)
                {
                    float len = length;
                    LiftTowerPlan plan = PlanOf((s, r) => Even(s, len, grade, 14f), len, out LiftTerrainSampler _);
                    if (plan.Clear)
                        plans.Add(plan);
                }
            Check(plans.Count > 80, "TB-31", $"only {plans.Count} lines were planned");
            float Mean(float spacing, out float lo, out float hi)
            {
                float sum = 0f;
                lo = float.MaxValue;
                hi = 0f;
                foreach (LiftTowerPlan plan in plans)
                {
                    int bars = 0;
                    foreach (LiftPlanSpan span in plan.Spans)
                        bars += SkiCatalog.EvenSpacingCount(span.LengthM, spacing);
                    float pitch = (plan.LengthM + (float)LiftPitchRules.TerminalRunsM("tbar")) / math.max(1, bars);
                    sum += pitch;
                    lo = math.min(lo, pitch);
                    hi = math.max(hi, pitch);
                }
                return sum / plans.Count;
            }
            float mean = Mean(tbar.SpacingM, out float min, out float max), less = Mean(10.4f, out float _, out float _), more = Mean(11.4f, out float _, out float _);
            Check(math.abs(mean - tbar.DesignSpacingM) < 0.05f * tbar.DesignSpacingM, "TB-31", $"a bar every {F(mean)} m on average, the design is {F(tbar.DesignSpacingM)}");
            Check(math.abs(mean - tbar.DesignSpacingM) < math.min(math.abs(less - tbar.DesignSpacingM), math.abs(more - tbar.DesignSpacingM)), "TB-31", $"another spacing is nearer: {F(less)} or {F(more)}");
            Check(min > 12f && max < 20f, "TB-31", $"a bar every {F(min)} to {F(max)} m");
            Report.Add($"bars on {plans.Count} planned lines: every {F(mean)} m on average ({F(min)} to {F(max)}); spacing 10.4 gives {F(less)}, 11.4 gives {F(more)}");
        }

        private struct Baked : ITBarReach
        {
            public float[] Reach;
            public float Get(int index) => Reach[index];
        }

        /// <summary>The mover's call, with the reach baked every ReachStepM as its job bakes it: on a planned line the riders' feet, from the seat the
        /// custody gives them, stay on the snow over the whole ride, however the wind blows. An empty bar hangs plumb at rest after the board
        /// window and on the way down. A bar whose riders left goes to rest without a jump.</summary>
        private static void Tb32OnTheLoop()
        {
            const float length = 330f;
            LiftTypeDef tbar = SkiCatalog.LiftById("tbar");
            Hill hill = (s, r) => Even(s, length, 0.24f, 14f) + (s > 12f && s < length - 14f ? 0.25f * math.sin((s - 12f) / 9f) * math.saturate((s - 12f) / 20f) * math.saturate((length - 14f - s) / 20f) : 0f);
            LiftTowerPlan plan = PlanOf(hill, length, out LiftTerrainSampler _);
            var snow = new HillGround { Hill = hill, Length = length };
            float3 Rope(float s)
            {
                int span = 0;
                while (span + 1 < plan.Spans.Length && s > plan.Nodes[span + 1].AlongM)
                    span++;
                return new float3(TBarRules.HalfGaugeM, plan.RopeAt(span, math.clamp(s, 0f, length)), s);
            }
            // the loop: up along +z from 0, the wheel, down; the load point at 10, the lane begins at 6. The loop starts in the middle of the lane.
            const double loop = 2.0 * length + 20.0, shift = 200.0;
            var lane = new TBarLane { StartS = (6.0 + shift) % loop, TopM = length - 6f, First = 3, Count = (int)math.ceil((length - 6f) / TBarRules.ReachStepM) + 1 };
            var reach = new Baked { Reach = new float[lane.First + lane.Count] };
            for (int i = 0; i < lane.Count; i++)
                reach.Reach[lane.First + i] = TBarRules.RawReach(ref snow, Rope(6f + i * TBarRules.ReachStepM), s_Up);
            var wind = new float2(0.12f, 0.09f);
            float worst = 0f, tilt = 0f;
            TBarRules.Pose At(float s, bool loaded, float since, float2 swing) =>
                TBarRules.PoseOnLane(ref reach, lane, (s + shift) % loop, loop, loaded, since, Rope(s), quaternion.identity, 0.2f, swing);
            for (float s = 9f; s < length - TBarRules.LetGoM; s += 0.37f)
            {
                TBarRules.Pose p = At(s, true, -1f, wind);
                for (int seat = 0; seat < TBarRules.Seats; seat++)
                {
                    float3 feet = p.StickPos + math.mul(p.StickRot, SkiCustodyRules.SeatOffset(seat, TBarRules.Seats, SkiCustodyRules.SeatLook.Bar, tbar.SeatTopM, tbar.SeatZM));
                    worst = math.max(worst, math.abs(feet.y - snow.HeightAt(new float2(TBarRules.HalfGaugeM, feet.z))));
                    float3 up = math.mul(math.mul(p.StickRot, SkiCustodyRules.SeatRotation(SkiCustodyRules.SeatLook.Bar)), math.up());
                    tilt = math.max(tilt, math.degrees(math.acos(math.clamp(up.y, -1f, 1f))));
                }
                if (s > 10f + TBarRules.BoardUntilM + TBarRules.EaseM)
                {
                    TBarRules.Pose e = At(s, false, -1f, float2.zero);
                    Check(math.abs(Rope(s).y - e.StickPos.y - TBarRules.RestReachM - TBarRules.BarPivot.y) < 1e-3f, "TB-32", $"the empty bar at {s:F0} m does not hang at rest");
                    Check(math.distance(At(s, false, 0f, float2.zero).StickPos, At(s, true, -1f, float2.zero).StickPos) < 1e-3f &&
                          math.distance(At(s, false, TBarRules.ReleaseS, float2.zero).StickPos, e.StickPos) < 1e-3f, "TB-32", $"the bar jumps when its riders leave at {s:F0} m");
                }
            }
            Check(worst < 0.02f, "TB-32", $"the feet miss the snow by up to {F(worst)} m");
            Check(tilt < 0.05f, "TB-32", $"the riders lean by {F(tilt)} degrees");
            TBarRules.Pose down = TBarRules.PoseOnLane(ref reach, lane, (length + 40.0 + shift) % loop, loop, true, -1f, Rope(100f), quaternion.identity, 0f, float2.zero);
            Check(math.abs(math.dot(down.StickRot, quaternion.identity)) > 0.99999f, "TB-32", "a bar on the way down pulls");
            Check(math.distance(At(100f, false, -1f, wind).StickPos, At(100f, false, -1f, float2.zero).StickPos) > 0.02f, "TB-32", "an empty bar does not swing");
            var bare = new TBarLane { StartS = 0.0 };
            TBarRules.Pose rest = TBarRules.PoseOnLane(ref reach, bare, 50.0, loop, true, -1f, Rope(100f), quaternion.identity, 0f, float2.zero);
            Check(math.abs(math.dot(rest.StickRot, quaternion.identity)) > 0.99999f, "TB-32", "a loop without a load point pulls");
            Report.Add($"the mover's pose on a planned line of 24 %: the feet miss the snow by up to {F(worst)} m");
        }

        /// <summary>The white track: its top faces up, its grooves lie under the riders' skis, it keeps off the tower, and it breaks into pieces
        /// with closed edges where rows are missing.</summary>
        private static void Tb33Track()
        {
            const int rows = 120;
            var at = new List<float2>();
            var dir = new List<float2>();
            var drawn = new List<bool>();
            float2 d = math.normalize(new float2(3f, 4f)), right = new float2(d.y, -d.x);
            for (int r = 0; r < rows; r++)
            {
                at.Add(new float2(500f, -200f) + right * TBarRules.HalfGaugeM + d * r);
                dir.Add(d);
                for (int c = 0; c < TBarTrackRules.Cells && r + 1 < rows; c++)
                    drawn.Add(r != 40 && r != 41 && r != 80 && (r < 90 || r > 99 || c < 5));   // two gaps, and a trail over the outer cells
            }
            var plan = new TBarTrackPlan();
            TBarTrackRules.Grid(plan, at, dir, 11.2f);
            int cells = TBarTrackRules.Faces(plan, rows, drawn), wanted = drawn.FindAll(x => x).Count;
            Check(cells == wanted, "TB-33", $"{cells} cells, expected {wanted}");
            int n = plan.Xz.Count, flat = 0, over = 0;
            Check(n == rows * 2 * TBarTrackRules.Columns && plan.Lift.Count == n && plan.Uv.Count == n && plan.Tangent.Count == n, "TB-33", "the lists differ in length");
            float inner = float.MaxValue, outer = 0f, end = 0f, innerMost = 0f, outerLeast = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                int c = i % (2 * TBarTrackRules.Columns), row = i / (2 * TBarTrackRules.Columns);
                if (c == 0)
                    innerMost = math.max(innerMost, math.dot(plan.Xz[i] - new float2(500f, -200f), right));
                if (c == TBarTrackRules.Columns - 1)
                    outerLeast = math.min(outerLeast, math.dot(plan.Xz[i] - new float2(500f, -200f), right));
                if (c >= TBarTrackRules.Columns)
                {
                    // a foot: under the ground, and at the outline far enough outside for a shoulder of at most 36 degrees
                    int top = i - TBarTrackRules.Columns;
                    float run = math.distance(plan.Xz[i], plan.Xz[top]), drop = plan.Lift[top] - plan.Lift[i];
                    bool outline = c == TBarTrackRules.Columns || c == 2 * TBarTrackRules.Columns - 1 || row == 0 || row == rows - 1;
                    Check(plan.Lift[i] < -0.1f && (outline ? drop < 0.73f * run : run < 1e-3f), "TB-33", $"row {row}, foot {c}: {F(drop)} m down over {F(run)} m");
                    continue;
                }
                float outM = math.dot(plan.Xz[i] - new float2(500f, -200f), right), along = math.dot(plan.Xz[i] - new float2(500f, -200f), d);
                inner = math.min(inner, outM);
                if (along < rows - 1 - TBarTrackRules.FlareLengthM - 0.01f)
                    outer = math.max(outer, outM);
                end = math.max(end, outM);
            }
            Check(inner >= TBarRules.TrackInnerM - 1e-3f && inner < TBarRules.TrackInnerM + 0.08f && outer <= TBarRules.TrackOuterM + 1e-3f && outer > TBarRules.TrackOuterM - 0.08f, "TB-33", $"the track lies {F(inner)} to {F(outer)} m from the axis");
            Check(innerMost > inner + 0.1f && innerMost <= inner + TBarTrackRules.RagInM && outerLeast < outer - 0.15f && outerLeast >= outer - TBarTrackRules.RagOutM, "TB-33", $"the edges waver to {F(innerMost)} and {F(outerLeast)} m");
            Check(math.abs(end - TBarRules.TrackOuterM - TBarTrackRules.FlareWidthM) < TBarTrackRules.RagOutM, "TB-33", $"the flare ends {F(end)} m from the axis");
            var edges = new Dictionary<(int, int), int>();   // the top's edges: one at a border has exactly one skirt
            foreach (List<int> tris in new[] { plan.Snow, plan.Grooves })
                for (int i = 0; i < tris.Count; i += 3)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int p = tris[i + k], q = tris[i + (k + 1) % 3];
                        if (p % (2 * TBarTrackRules.Columns) < TBarTrackRules.Columns && q % (2 * TBarTrackRules.Columns) < TBarTrackRules.Columns)
                            edges[(p, q)] = (edges.TryGetValue((p, q), out int had) ? had : 0) + 1;
                    }
                    float2 a = plan.Xz[tris[i]], b = plan.Xz[tris[i + 1]] - a, c = plan.Xz[tris[i + 2]] - a;
                    float up = b.y * c.x - b.x * c.y;   // the y of cross(b, c), positive = seen from above
                    if (math.abs(up) < 1e-4f)
                        flat++;   // a skirt
                    else if (up < 0f)
                        over++;
                }
            Check(over == 0 && flat > 0, "TB-33", $"{over} triangles face down, {flat} skirt triangles");
            int open = 0;
            foreach (KeyValuePair<(int, int), int> e in edges)
                if (e.Value != 1 || !edges.ContainsKey((e.Key.Item2, e.Key.Item1)))
                    open++;
            Check(open == 0, "TB-33", $"{open} open edges");
            // each rider's skis are inside a groove
            for (int seat = 0; seat < TBarRules.Seats; seat++)
            {
                TBarRules.RiderSeat(seat, out float3 pos, out quaternion _);
                float outM = TBarRules.HalfGaugeM + pos.x;
                bool inside = false;
                for (int i = 0; i < plan.Grooves.Count; i += 6)
                {
                    float lo = math.dot(plan.Xz[plan.Grooves[i]] - new float2(500f, -200f), right), hi = math.dot(plan.Xz[plan.Grooves[i + 2]] - new float2(500f, -200f), right);
                    inside |= outM - lo > 0.12f && hi - outM > 0.12f;
                }
                Check(inside, "TB-33", $"seat {seat}: no groove under the skis {F(outM)} m from the axis");
            }
            // a thaw: about the share of the rows, in patches, never a row back that was gone
            int full = 0, half = 0, grew = 0, changes = 0;
            for (int r = 0; r < 4000; r++)
            {
                full += TBarTrackRules.Shows(r, 7u, 1f) ? 1 : 0;
                half += TBarTrackRules.Shows(r, 7u, 0.5f) ? 1 : 0;
                grew += TBarTrackRules.Shows(r, 7u, 0.3f) && !TBarTrackRules.Shows(r, 7u, 0.6f) ? 1 : 0;
                changes += r > 0 && TBarTrackRules.Shows(r, 7u, 0.5f) != TBarTrackRules.Shows(r - 1, 7u, 0.5f) ? 1 : 0;
                Check(!TBarTrackRules.Shows(r, 7u, 0f), "TB-33", "snow at share 0");
            }
            Check(full == 4000 && half > 1600 && half < 2400 && grew == 0 && changes < 800, "TB-33", $"share 1: {full}, share 0.5: {half} of 4000 rows, {changes} edges, {grew} rows come back");
            // the snow under the riders: between two rows it goes over evenly, off the track there is none
            var lifts = new LiftRows { Rows = new[] { 0.1f, 0.1f, 0.25f, 0f } };
            foreach ((float along, float want) in new[] { (-0.1f, 0f), (0f, 0.1f), (0.5f, 0.1f), (1.5f, 0.175f), (2f, 0.25f), (2.5f, 0.125f), (3f, 0f), (3.1f, 0f) })
            {
                float got = TBarTrackRules.LiftAlong(ref lifts, 0, 4, along);
                Check(math.abs(got - want) < 1e-4f, "TB-33", $"{F(along)} m past the first row the snow is {F(got)} m high, expected {F(want)}");
            }
            Check(TBarTrackRules.LiftAlong(ref lifts, 0, 0, 0f) == 0f && TBarTrackRules.RowsOf(0f) == 0, "TB-33", "a line without a load point has a track");
            // the same lists take the next layout
            for (int i = 0; i < drawn.Count; i++)
                drawn[i] = false;
            Check(TBarTrackRules.Faces(plan, rows, drawn) == 0 && plan.Snow.Count + plan.Grooves.Count == 0, "TB-33", "a track without cells");
        }

        private struct LiftRows : ITBarReach
        {
            public float[] Rows;
            public float Get(int index) => Rows[index];
        }

        /// <summary>The other lift types keep one cap, one floor and the shortest member first.</summary>
        private static void Tb24OtherTypes()
        {
            foreach (string id in new[] { "fixedGrip", "detachable", "gondola", "tram" })
            {
                LiftTowerPlanConstants c = LiftTowerPlanConstants.For(id);
                LiftTowerPlan plan = new LiftTowerPlanner().Plan((s, l) => 100f + 0.2f * s, 900f, 110f, 290f, c);
                Check(plan.SampleCapM.Length == plan.SampleAlongM.Length && Array.TrueForAll(plan.SampleCapM, x => x == c.MaxRopeAboveGroundM), "TB-24", $"{id}: the cap is not {c.MaxRopeAboveGroundM}");
                bool order = !c.FollowsGround && c.PreferredMember == 0;
                for (int m = 0; m < c.Ladder.Length; m++)
                    order &= c.MemberAt(m) == m && c.MemberSteps(m) == m;
                Check(order, "TB-24", $"{id}: the shortest member is not first");
                Check(LiftLineInput.TBarLine(plan, false, false, null, true, null) == TBarRefusal.None, "TB-24", $"{id}: has a T-bar's refusal");
            }
            LiftTowerPlanConstants t = LiftTowerPlanConstants.For("tbar");
            Check(t.MemberAt(0) == TBarRules.Tower44 && t.MemberAt(1) == TBarRules.Tower48 && t.MemberAt(2) == TBarRules.Tower41 && t.MemberSteps(TBarRules.Tower41) == 2, "TB-24", "44, 48, 41");
        }
    }
}
