// SkiPoseRules: how a skier's body works on a run. The game has no ski animation and a mod cannot move single bones, so the body shows one
// moment of a clip the game has: the way down of the first squat in Gympark_Squats. Its time is the bend of the knees. MoveJob picks it from
// the speed and the lean, SkiRiderComposeSystem writes it, and the poles take the hands of the same moment.
// Pure and Burst-safe. Host tests: tests/LiftBatch SkiPoseTests (SP-*).
// Engine notes: EngineNotes/SkiPoseRules.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What the body of one skier shows this frame, from MoveJob to SkiRiderComposeSystem.PoseJob.</summary>
    internal struct SkierLook
    {
        public float T;      // the time in the clips, s
        public float W;      // 0 = the skier's own clip, 1 = Clip
        public byte Clip;    // SkiPoseRules.Clip*
    }

    internal static class SkiPoseRules
    {
        /// <summary>Off switch: false = every skier holds the one still frame of before (RiderGearRules.SquatPinT).</summary>
        public static readonly bool Posture = true;

        /// <summary>That still frame, by StanceVariant.</summary>
        public static float StillFrame(int variant) => 41.1f + variant;

        /// <summary>The clips a skier can show in place of its squat (SkierLook.Clip).</summary>
        public const byte ClipNone = 0, ClipIdle = 1, ClipSit = 2, ClipCheer = 3;

        /// <summary>The clips' frames a second.</summary>
        public const float Fps = 30f;

        /// <summary>The first squat goes down from 16 deg of knee at frame 34 to 104 deg at frame 60, both feet planted. A skier uses this part
        /// of it: 34 to 82 deg.</summary>
        public const float FrameMin = 38f, FrameMax = 47f;

        /// <summary>The frame between two turns: standing slow, and at BentMps and faster.</summary>
        private const float SlowFrame = 38.8f, FastFrame = 41.2f, BentMps = 12f;

        /// <summary>How far a skier sinks into the middle of a turn, frames, by level. A frame is about 5 deg of knee.</summary>
        private const float SinkFrames = 2.6f, SinkPerTier = 0.8f;

        /// <summary>No two skiers stand alike: this much either way, frames.</summary>
        private const float OwnFrames = 0.6f;

        /// <summary>The body leans ahead by this share of SkiCarrierRules.ForwardTiltDeg when it is slow, and all of it from BentMps on.</summary>
        private const float SlowTiltShare = 0.5f;

        /// <summary>Where in a turn the skier is at arc <paramref name="s"/>: 0 between two turns, 1 in the middle of one. From the line, not from
        /// the lean: the lean holds its cap through most of a turn and changes sides in a fifth of a second, too fast for knees.</summary>
        public static float Turn(in SkiLine line, in SkiPath path, float s)
        {
            float wave = math.max(1f, line.WaveM);
            float w = math.sin(2f * math.PI * (s - path.SStart) / wave + line.Phase) * math.saturate(math.min(s - path.SStart, path.SEnd - s) / (0.5f * wave));
            return w * w;
        }

        /// <summary>The frame of the squat a skier shows: up between two turns, down in the turn (<paramref name="turn"/>, see Turn), lower when
        /// fast. <paramref name="own"/>: -1..1, the skier's own habit.</summary>
        public static float Frame(float speedMps, float turn, int tier, float own)
        {
            float frame = math.lerp(SlowFrame, FastFrame, math.saturate(speedMps / BentMps));
            frame += math.saturate(turn) * (SinkFrames + SinkPerTier * math.clamp(tier, 0, 3)) + math.clamp(own, -1f, 1f) * OwnFrames;
            return math.clamp(frame, FrameMin, FrameMax);
        }

        /// <summary>The skier's own habit, -1..1, from its body entity.</summary>
        public static float Own(int index, int version) => (math.hash(new int2(index, version)) >> 8) * (2f / 16777216f) - 1f;

        public static float TiltRad(float speedMps, float fullRad) => fullRad * math.lerp(SlowTiltShare, 1f, math.saturate(speedMps / BentMps));

        /// <summary>The middle of the hands at a frame of the squat, body frame (y up from the soles, z ahead), m. Read offline from
        /// Male_ and Female_Gympark_Squats, frames 34 to 48 (the same to the millimeter; tools/anim-clips.cjs).</summary>
        public static float3 Hand(float frame)
        {
            float f = math.clamp(frame, 34f, 48f) - 34f;
            int i = math.min((int)f, 13);
            float2 a = HandAt(i), b = HandAt(i + 1);
            float2 h = math.lerp(a, b, f - i);
            return new float3(0f, h.x, h.y);
        }

        private static float2 HandAt(int i)
        {
            switch (i)
            {
                case 0: return new float2(0.930f, 0.017f);
                case 1: return new float2(0.928f, 0.017f);
                case 2: return new float2(0.923f, 0.024f);
                case 3: return new float2(0.916f, 0.043f);
                case 4: return new float2(0.910f, 0.071f);
                case 5: return new float2(0.907f, 0.108f);
                case 6: return new float2(0.909f, 0.151f);
                case 7: return new float2(0.917f, 0.195f);
                case 8: return new float2(0.932f, 0.238f);
                case 9: return new float2(0.953f, 0.277f);
                case 10: return new float2(0.976f, 0.309f);
                case 11: return new float2(0.999f, 0.334f);
                case 12: return new float2(1.019f, 0.352f);
                case 13: return new float2(1.033f, 0.364f);
                default: return new float2(1.040f, 0.372f);
            }
        }

        /// <summary>Standing at the side: the squat's frame while it stands (upright), how much deeper it goes while it brakes, and how far it
        /// plays into Idle and back. Idle's first two seconds: the arms hang, from frame 68 a hand comes up and would leave the pole.</summary>
        public const float StandFrame = 36f;
        private const float BrakeFrames = 5f, IdleS = 0.85f;

        /// <summary>The middle of the hands in Idle, frames 36 to 62, body frame, m.</summary>
        private static readonly float3 IdleHand = new float3(-0.02f, 0.96f, 0.01f);

        /// <summary>The body of a skier near its stop, <paramref name="frame"/> = its frame on the run. It brakes on bent knees, rises, and
        /// stands in Idle. The two clips blend at one time, so the squat waits where it stands upright and Idle plays only while it has all of
        /// the body (<paramref name="stoodS"/> since it came, <paramref name="leaveS"/> until it goes). <paramref name="cheers"/>: it cheers
        /// before it goes, the poles stand in the snow meanwhile.</summary>
        public static SkierLook Stand(in SkiStop p, float s, float frame, float stoodS, float leaveS, float own, bool cheers, out float3 hand)
        {
            float up = SkiStopRules.Upright(p, s), across = SkiStopRules.Across(p, s);
            frame = math.clamp(frame + (s < p.S ? BrakeFrames * across : 0f), FrameMin, FrameMax);
            frame = math.lerp(frame, StandFrame, up);
            if (cheers && s >= p.S)
            {
                hand = math.lerp(Hand(frame), IdleHand, up);
                if (s > p.S)
                    return new SkierLook { T = frame / Fps };
                if (leaveS < SkiStopRules.CheerS)
                    return Cheer(SkiStopRules.CheerS - leaveS);
                leaveS -= SkiStopRules.CheerS;
            }
            float play = up >= 1f ? SkierClear.Smooth(math.min(stoodS, leaveS) / 2f) : 0f;
            float t = frame / Fps + play * IdleS * (0.5f - 0.5f * math.cos(2f * math.PI * stoodS / (7f + 1.5f * own)));
            hand = math.lerp(Hand(frame), IdleHand, up);
            return new SkierLook { T = t, W = up, Clip = ClipIdle };
        }

        /// <summary>Mood_Celebration has both arms up from frame 28 to 44, the feet on the ground. The arms come up while the clip gets its weight,
        /// go down and up twice with the knees, and come down again.</summary>
        private const float ArmsUpFrame = 40f, PumpFrames = 12f, ArmsS = 0.5f, PumpsS = 1.8f;

        /// <summary><paramref name="t"/>: s since the cheer began. Idle leaves first: the second clip changes only while it has no weight.</summary>
        private static SkierLook Cheer(float t)
        {
            if (t < ArmsS)
                return new SkierLook { T = StandFrame / Fps, W = 1f - SkierClear.Smooth(t / ArmsS), Clip = ClipIdle };
            t -= ArmsS;
            float up = SkierClear.Smooth(math.min(t, 2f * ArmsS + PumpsS - t) / ArmsS), pump = math.saturate((t - ArmsS) / PumpsS);
            float frame = math.lerp(StandFrame, ArmsUpFrame, up) - PumpFrames * (0.5f - 0.5f * math.cos(4f * math.PI * pump));
            return new SkierLook { T = frame / Fps, W = up, Clip = ClipCheer };
        }

        /// <summary>Ground_SitDown goes from standing (frame 0) to a deep crouch with one hand on the ground. From frame 20 on the feet leave the
        /// skis, so a fall uses it only up to here. Played backward it is the way up.</summary>
        private const float SitFrame = 19f;

        /// <summary>The body of a skier who falls: it goes down over the last meters, sits, gets up, stands (Idle, while others of its group still
        /// wait), and skis on. The second clip changes only while it has no weight. <paramref name="lie"/>: 1 = the poles lie in the snow.</summary>
        public static SkierLook Fall(in SkiStop p, float s, float frame, float stoodS, float leaveS, float own, out float3 hand, out float lie)
        {
            lie = 0f;
            if (s < p.S)
            {
                float down = SkiStopRules.Down(p, s, 0f, own);
                lie = SkierClear.Smooth((down - 0.3f) / 0.5f);
                hand = Hand(frame);
                return new SkierLook { T = math.lerp(frame, SitFrame, down) / Fps, W = SkierClear.Smooth((down - 0.32f) / 0.6f), Clip = ClipSit };
            }
            float up = SkiStopRules.Upright(p, s);
            frame = math.lerp(frame, StandFrame, up);
            hand = math.lerp(Hand(frame), IdleHand, up);
            if (s > p.S)
                return new SkierLook { T = frame / Fps };
            float sit = SkiStopRules.FallSitS(own), rise = stoodS - sit, ready = rise - SkiStopRules.RiseS, wait = ready - SkiStopRules.ReadyS;
            lie = 1f - SkierClear.Smooth((rise - 0.4f) / 1.1f);
            if (wait > 0f)
                return new SkierLook { T = StandFrame / Fps, W = SkierClear.Smooth(math.min(wait, leaveS) / 0.8f), Clip = ClipIdle };
            if (ready > 0f)
                return new SkierLook
                {
                    T = math.max(FirstS, StandFrame / Fps * SkierClear.Smooth((ready - 0.4f) / 0.8f)), W = 1f - SkierClear.Smooth(ready / 0.4f), Clip = ClipSit,
                };
            float sway = SkierClear.Smooth(math.min(stoodS, -rise) / 0.5f) * (1f - math.cos(2f * math.PI * stoodS / 1.7f));
            return new SkierLook { T = math.max(FirstS, (SitFrame * (1f - SkierClear.Smooth(rise / SkiStopRules.RiseS)) - sway) / Fps), W = 1f, Clip = ClipSit };
        }

        /// <summary>A clip time of 0 means none.</summary>
        private const float FirstS = 1e-3f;

        /// <summary>The boarders' clip (Vehicle_Scooter01Stopped) is a loop of 122 frames in which hands and feet stand still and the hips and
        /// the head move a little: it plays. The only clip with the feet as wide as the bindings has no deeper knee.</summary>
        public const float BoardLoopS = 121f / Fps;

        public static float BoardTime(float clockS, float own) => math.fmod(math.max(0f, clockS) + (own + 1f) * 0.5f * BoardLoopS, BoardLoopS);
    }
}
