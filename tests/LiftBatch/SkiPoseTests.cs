// The skiers' bodies on a run (SkiPoseRules) and at a stop (SkiStopRules). Where-tags `pose/SP-n`; what each pins stands at its method.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    internal static class SkiPoseTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "pose/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Runs();
            Poles();
            Tables();
            Stands();
            Falls();
        }

        // SP-6: a fall: no jump, and the second clip changes only while it has no weight; the crouch never uses the frames where the feet leave the
        // skis; it always gets up before it goes on; the poles lie flat on the snow. How often: rarer on an easy trail than on a hard one.
        private static void Falls()
        {
            const float dt = 1f / 60f;
            float mostT = 0f, mostW = 0f, mostDown = 0f, longest = 0f;
            for (int k = 0; k < 200; k++)
            {
                byte tier = (byte)(k % 4);
                float own = k / 100f - 1f, v = 4f + 0.05f * k, s = 60f, time = 0f, came = -1f, leave = 0f, downWas = -1f;
                SkiLine line = SkiCarrierRules.LineFor(tier, (uint)k * 77u);
                Check(SkiStopRules.Plan(line, 12f, 0f, 100f, 13f, SkiStopRules.FallBrakeMps2, out SkiStop at), "SP-6", "no room for a fall");
                var path = new SkiPath { SEnd = 1000f };
                SkierLook was = default;
                for (; s < 115f && time < 90f; time += dt)
                {
                    float speed = SkiStopRules.Speed(at, s, v), next = s + speed * dt;
                    if (s <= at.S && next >= at.S && came < 0f)
                    {
                        came = time;
                        leave = time + SkiStopRules.FallS(own) + (k % 3) * 4f;   // alone, or its family still comes
                    }
                    if (s <= at.S && next >= at.S && time < leave)
                        next = at.S;
                    s = next;
                    float stood = came < 0f ? 0f : time - came, frame = SkiPoseRules.Frame(speed, SkiPoseRules.Turn(line, path, s), tier, own);
                    SkierLook look = SkiPoseRules.Fall(at, s, frame, stood, came < 0f ? 0f : leave - time, own, out _, out float lie);
                    float down = SkiStopRules.Down(at, s, stood, own);
                    if (downWas >= 0f)
                    {
                        mostDown = math.max(mostDown, math.abs(down - downWas) / dt);
                        mostW = math.max(mostW, math.abs(look.W - was.W) / dt);
                        mostT = math.max(mostT, math.abs(look.T - was.T) / dt);
                        Check(look.Clip == was.Clip || math.min(look.W, was.W) < 0.01f, "SP-6", $"the clip changes from {was.Clip} at {was.W:F2} to {look.Clip} at {look.W:F2}");
                    }
                    Check(look.T > 0f && (look.Clip != SkiPoseRules.ClipSit || look.W < 0.5f || look.T <= 30f / SkiPoseRules.Fps), "SP-6", $"the crouch shows {look.T:F2} s at {look.W:F2}");
                    Check(s <= at.S || down == 0f && lie == 0f && look.W < 0.02f, "SP-6", "it skis on before it stands");
                    was = look;
                    downWas = down;
                }
                Check(time < 60f && was.W == 0f, "SP-6", $"skier {k} stays down");
                longest = math.max(longest, SkiStopRules.FallS(own));
            }
            Check(mostT < 3f && mostW < 6f && mostDown < 4f, "SP-6", $"the clip runs at {mostT:F2}, the blend changes by {mostW:F1} a second, it goes down by {mostDown:F1} a second");
            RiderGearRules.LyingPoles(float3.zero, quaternion.identity, out float3 pole, out quaternion turn);
            float3 grip = pole + math.mul(turn, RiderGearRules.PoleHand), tip = pole + math.mul(turn, RiderGearRules.PoleTip);
            Check(math.abs(grip.y - tip.y) < 1e-3f && grip.y > RiderGearRules.BasketR && grip.y < 0.08f && grip.z > tip.z + 1f, "SP-6", $"the poles lie from {grip} to {tip}");
            for (byte t = 0; t < 4; t++)
                for (sbyte b = 1; b <= 4; b++)
                    Check(SkiStopRules.FallShare(t, b) == (b < t + 1 ? 1f / 150f : b == t + 1 ? 1f / 40f : 1f / 12f), "SP-6", $"tier {t}, band {b}: {SkiStopRules.FallShare(t, b)}");
            Report.Add($"a fall: the clip at most {mostT:F2} times its speed, the blend {mostW:F1} a second; on its feet after {longest:F1} s at most");
        }

        // SP-5: a stop at the side of the trail: no jump in the clip's time, the blend or the hands from the last turn to the next one; Idle plays
        // only while it has all of the body. A cheer: the same, and the arms come down before the skier goes on.
        private static void Stands()
        {
            const float dt = 1f / 60f;
            float mostT = 0f, mostW = 0f, mostHand = 0f, most = 0f, least = 9f;
            int cheered = 0;
            for (int k = 0; k < 400; k++)
            {
                byte tier = (byte)(k % 4);
                bool cheers = k >= 200;
                float own = k / 200f - 1f, v = 4f + 0.025f * k, s = 60f, time = 0f, came = -1f, leave = 0f, armsUp = 0f;
                SkiLine line = SkiCarrierRules.LineFor(tier, (uint)k * 77u);
                Check(SkiStopRules.Plan(line, 12f, 0f, 100f, k % 2 == 0 ? 13f : -13f, SkiStopRules.BrakeMps2, out SkiStop at) && at.In >= SkiStopRules.RampMinM, "SP-5", "no room for a stop");
                SkierLook was = default;
                float3 handWas = float3.zero;
                for (; s < 115f && time < 90f; time += dt)
                {
                    float speed = SkiStopRules.Speed(at, s, v), next = s + speed * dt;
                    if (s <= at.S && next >= at.S && came < 0f)
                    {
                        came = time;
                        leave = time + SkiStopRules.CheerStandS + 0.05f * k;
                    }
                    if (s <= at.S && next >= at.S && time < leave)
                        next = at.S;
                    s = next;
                    var path = new SkiPath { SEnd = 1000f };
                    float frame = SkiPoseRules.Frame(speed, SkiPoseRules.Turn(line, path, s), tier, own);
                    SkierLook look = SkiPoseRules.Stand(at, s, frame, came < 0f ? 0f : time - came, came < 0f ? 0f : leave - time, own, cheers && came >= 0f, out float3 hand);
                    armsUp += look.Clip == SkiPoseRules.ClipCheer && look.W > 0.9f && look.T >= 27f / SkiPoseRules.Fps && look.T <= 44f / SkiPoseRules.Fps ? dt : 0f;
                    if (was.T > 0f)
                    {
                        Check(look.Clip == was.Clip || math.min(look.W, was.W) < 0.02f, "SP-5", $"the clip changes from {was.Clip} at {was.W:F2} to {look.Clip} at {look.W:F2}");
                        mostT = math.max(mostT, math.abs(look.T - was.T) / dt);
                        mostW = math.max(mostW, math.abs(look.W - was.W) / dt);
                        mostHand = math.max(mostHand, math.distance(hand, handWas) / dt);
                    }
                    most = math.max(most, look.T);
                    least = math.min(least, look.T);
                    Check(look.W >= 1f || look.T <= SkiPoseRules.FrameMax / SkiPoseRules.Fps + 1e-3f, "SP-5", $"the squat shows at {look.T:F2} s with Idle at {look.W:F2}");
                    was = look;
                    handWas = hand;
                }
                Check(time < 60f && was.W == 0f, "SP-5", $"skier {k} never leaves");
                Check(armsUp > 1.5f == cheers, "SP-5", $"skier {k} has its arms up for {armsUp:F1} s");
                cheered += armsUp > 1.5f ? 1 : 0;
            }
            Check(cheered == 200 && mostT < 2.5f && mostW < 4f && mostHand < 1.6f, "SP-5", $"the clip runs at {mostT:F2}, the blend changes by {mostW:F1} a second, the hands move {mostHand:F2} m/s");
            Check(least >= 27.9f / SkiPoseRules.Fps && most < 2.1f, "SP-5", $"the clips show {least:F2} to {most:F2} s");
            Report.Add($"a stop: the clip at most {mostT:F2} times its speed, the blend {mostW:F1} a second, the hands {mostHand:F2} m/s; clip time {least:F2} to {most:F2} s");
        }

        internal static UniformSpine Trail(float lengthM, float widthM, uint seed)
        {
            int n = (int)(lengthM / 20f) + 1;
            var pos = new float2[n];
            var width = new float[n];
            float2 at = float2.zero;
            for (int i = 0; i < n; i++)
            {
                pos[i] = at;
                width[i] = widthM;
                float yaw = 0.5f * math.sin(i * 0.15f + seed);
                at += 20f * new float2(math.sin(yaw), math.cos(yaw));
            }
            var source = new PolylineSpine(pos, width);
            return UniformSpine.Of(ref source);
        }

        // SP-1: whole runs of 400 skiers through the real line and pose: the knees go down in every turn and up between two, more with the level,
        // lower when fast, inside the part of the clip with both feet planted, and never faster than a person bends them.
        // SP-2: the lean always points to the middle of the turn, at every level and speed.
        private static void Runs()
        {
            var most = new float[4];
            var least = new float[4];
            float fastest = 0f, outside = 0f, steady = 0f;
            int turns = 0;
            for (int k = 0; k < 4; k++)
                least[k] = float.MaxValue;
            for (uint seed = 1; seed <= 400; seed++)
            {
                byte tier = (byte)(seed % 4);
                UniformSpine trail = Trail(700f, 30f + seed % 30, seed);
                SkiLine line = SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(tier, math.hash(new uint2(seed, 5u))), SkiCarrierRules.UsableRef(trail.Half));
                var path = new SkiPath { SStart = 0f, SEnd = trail.LengthM };
                float own = SkiPoseRules.Own((int)seed * 31, 1);
                Check(own >= -1f && own <= 1f, "SP-1", $"own {own}");
                float was = -1f, s = 60f;
                while (s < path.SEnd - 60f)
                {
                    SkiPose p = SkiCarrierRules.Pose(ref trail, line, path, s);
                    float f = SkiPoseRules.Frame(p.SpeedMps, SkiPoseRules.Turn(line, path, s), tier, own);
                    if (was >= 0f)
                        fastest = math.max(fastest, math.abs(f - was) * 60f);
                    was = f;
                    most[tier] = math.max(most[tier], f);
                    least[tier] = math.min(least[tier], f);
                    // SP-2: a step toward the lean is a step toward the turn's middle
                    float2 a = SkiCarrierRules.Point(ref trail, line, path, s - 3f), b = SkiCarrierRules.Point(ref trail, line, path, s + 3f);
                    float2 middle = 0.5f * (a + b) - p.Position, right = new float2(p.Heading.y, -p.Heading.x);
                    if (math.abs(p.LeanRad) > math.radians(3f))
                    {
                        turns++;
                        if (math.dot(middle, right) * p.LeanRad <= 0f)
                            outside++;
                    }
                    if (SkiPoseRules.Turn(line, path, s) < 0.02f)
                        steady = math.max(steady, f - own * 0.6f);
                    s = SkiCarrierRules.Advance(s, 1f / 60f, p);
                }
            }
            for (int t = 0; t < 4; t++)
                Check(least[t] >= SkiPoseRules.FrameMin && most[t] <= SkiPoseRules.FrameMax && most[t] - least[t] > 3f, "SP-1",
                      $"tier {t}: frames {least[t]:F1} to {most[t]:F1}");
            Check(most[3] > most[0] + 1.5f, "SP-1", $"an expert goes {most[3]:F1} down, a beginner {most[0]:F1}");
            Check(steady < 41.5f, "SP-1", $"between two turns the knees stay at frame {steady:F1}");
            Check(fastest < 45f, "SP-1", $"the clip runs at {fastest:F0} frames a second");   // 1.5 x a gym squat at most
            Check(turns > 50000 && outside == 0f, "SP-2", $"{outside} of {turns} frames lean out of the turn");
            Report.Add($"knees: frames {least[0]:F1}-{most[0]:F1} (green) to {least[3]:F1}-{most[3]:F1} (double black) of the squat, at most {fastest:F0} frames a second");
        }

        // SP-3: at every frame the grips are in the hands and the tips keep their margin over the snow, on slopes and rolls.
        private static void Poles()
        {
            // the still stance of before had its lower tip up to 0.11 m under the plane at the steepest roll on flat ground
            float worstGrip = 0f, worstTip = float.MaxValue, low = 0f;
            for (float frame = SkiPoseRules.FrameMin; frame <= SkiPoseRules.FrameMax; frame += 0.5f)
                for (float slope = 0f; slope <= 35f; slope += 5f)
                    for (float roll = -32f; roll <= 32f; roll += 8f)
                        for (float speed = 0f; speed <= 14f; speed += 7f)
                        {
                            float sl = math.radians(slope), tilt = SkiPoseRules.TiltRad(speed, math.radians(SkiCarrierRules.ForwardTiltDeg));
                            float3 hand = SkiPoseRules.Hand(frame), normal = new float3(0f, math.cos(sl), math.sin(sl));
                            float pitch = SkiCarrierRules.BodySlopeShare * sl + tilt;
                            quaternion body = math.mul(quaternion.RotateZ(math.radians(roll)), quaternion.RotateX(pitch));
                            if (math.abs(roll) > 12f && (frame < 42f || speed < 5f))
                                continue;   // a skier that leans that far is fast and down in its turn
                            float counter = RiderGearRules.PoleCounterRad(body, normal, pitch, RiderGearRules.TipMarginM, hand);
                            RiderGearRules.CounterPose(float3.zero, body, counter, hand, out float3 at, out quaternion rot);
                            worstGrip = math.max(worstGrip, math.distance(at + math.mul(rot, RiderGearRules.PoleHand), math.mul(body, hand)));
                            float tip = RiderGearRules.TipClearance(body, normal, counter, hand);
                            if (counter > 0f)
                                worstTip = math.min(worstTip, tip);
                            else
                                low = math.min(low, tip);
                        }
            Check(worstGrip < 0.002f, "SP-3", $"a grip {worstGrip:F3} m out of the hand");
            Check(worstTip >= RiderGearRules.TipMarginM - 1e-3f, "SP-3", $"a tip {worstTip:F3} m over the snow");
            Check(low > -0.11f, "SP-3", $"a tip {low:F3} m under the snow");
            Report.Add($"poles: grips within {worstGrip * 1000f:F1} mm of the hands, the lowest tip {math.min(worstTip, low):F3} m over the snow");
        }

        // SP-4: the hands' table has no step; the boarders' clip time runs and stays inside the loop.
        private static void Tables()
        {
            float3 was = SkiPoseRules.Hand(30f);
            for (float f = 30f; f < 52f; f += 0.05f)
            {
                float3 h = SkiPoseRules.Hand(f);
                Check(math.distance(h, was) < 0.004f && h.y > 0.9f && h.y < 1.05f, "SP-4", $"the hands at frame {f:F2}: {h}");
                was = h;
            }
            for (int v = 0; v < 3; v++)   // the still frames of before lie on the same table
                Check(math.distance(SkiPoseRules.Hand(41f + v), RiderGearRules.StanceHand(v)) < 0.003f, "SP-4", $"variant {v}");
            for (int k = 0; k < 2000; k++)
            {
                float t = SkiPoseRules.BoardTime(k * 0.7f, SkiPoseRules.Own(k, 3));
                Check(t >= 0f && t < SkiPoseRules.BoardLoopS, "SP-4", $"the boarders' time {t}");
            }
        }
    }
}
