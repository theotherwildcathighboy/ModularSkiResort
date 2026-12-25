// The T-bar's pure rules (TBarRules.cs, R342-TBAR-PLAN.md sections 2 and 3). Where-tags `tbar/...`, TB-1 to TB-18.
// Pinned:
// - The crossbar of a pulling bar is 0.80 m over the riders' feet on every even grade from -10 to 45 %, the feet on the snow (TB-1, TB-2).
// - The rope point stays in the hanger's clamp and the crossbar at the reach, for any engage, yaw and turn (TB-3).
// - A rider stands upright on its seat, 0.18 m ahead of the crossbar, on any heading (TB-4).
// - The eases: no jump, ready before the board window, at rest before the top wheel, seating never moves a bar (TB-5 to TB-8).
// - The unload window at game speed 8 (TB-9).
// - The band: the plan's table, the inverse of the reach, the station rope, the towers per grade (TB-10 to TB-13).
// - The refusals: each limit on both sides, the order, the keys (TB-14 to TB-16).
// - Whole lines: real tower plans on even and rough slopes keep the feet on the snow under a sagging rope (TB-17), and the look of a
//   row of empty bars (TB-18).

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
            // the plan's table (R342 section 0) leaves out the feet 0.18 m ahead: that adds grade x 0.18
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
    }
}
