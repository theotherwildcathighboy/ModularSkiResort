// SkiStopRules: a skier who stops at the side of a trail for a moment. The stop is a place on the run; the line eases over to it, the skier
// brakes, turns the skis across the slope, stands, and eases back. Line, speed and body are pure functions of the arc, so nothing jumps.
// Where a stop may be: SkiRestSpots (a worker). Who stops, and how long: SkiCarrierSystem.Rest.cs. Nothing is saved.
// Pure, Burst-safe. Gate: tests/TrailBatch TB-RS. Engine notes: EngineNotes/SkiStopRules.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One stop of one skier.</summary>
    public struct SkiStop
    {
        public float S;            // the arc it stands at
        public float Off;          // how far from the middle, m, right positive
        public float In, Out;      // the line eases over before S and back after it, m; In 0 = no stop
        public float Brake;        // m/s2

        public bool Any => In > 0f;
    }

    public static class SkiStopRules
    {
        /// <summary>Off switch: false = nobody takes a break on a trail (a party still waits for one who fell).</summary>
        public static readonly bool Stops = true;

        /// <summary>Off switch: false = nobody falls.</summary>
        public static readonly bool Falls = true;

        /// <summary>Off switch: false = nobody cheers. Only who stands at the side cheers.</summary>
        public static readonly bool Cheers = true;

        /// <summary>The trails need places at the side.</summary>
        public static bool NeedPlaces => Stops || Falls;

        /// <summary>The last part of a group's stop, when it cheers before it goes on (s), and how long a skier stands at least to join in.</summary>
        public const float CheerS = 4f, CheerStandS = CheerS + 1.5f;

        /// <summary>A fall: the skier brakes hard and goes down over the last meters.</summary>
        public const float FallBrakeMps2 = 5f, FallInM = 5f;

        /// <summary>It sits in the snow for a moment, gets up, and takes its stance (s).</summary>
        private const float SitS = 3.3f, SitOwnS = 0.7f;
        public const float RiseS = 1.2f, ReadyS = 1.2f;

        public static float FallSitS(float own) => SitS + SitOwnS * own;

        /// <summary>From the fall to its feet.</summary>
        public static float FallS(float own) => FallSitS(own) + RiseS + ReadyS;

        /// <summary>How often a skier falls on a trail with a free place: rarely below its level, more often on a trail that is too hard. Bands as
        /// SkiCarrierRules.BandFits reads them.</summary>
        public static float FallShare(byte tier, sbyte band)
        {
            int over = (band < 0 ? 2 : band) - tier - 1;
            return over < 0 ? 1f / 150f : over == 0 ? 1f / 40f : 1f / 12f;
        }

        /// <summary>0 = on its feet, 1 = down in the snow. <paramref name="stoodS"/>: s since it came to its place.</summary>
        public static float Down(in SkiStop p, float s, float stoodS, float own) =>
            s < p.S ? SkierClear.Smooth(1f - (p.S - s) / FallInM) : s > p.S ? 0f : 1f - SkierClear.Smooth((stoodS - FallSitS(own)) / RiseS);

        /// <summary>A skier who falls ends with the skis across the slope and the hill on its left, where the clip puts its hand down.</summary>
        public static float FallYawRad(float own) => -math.radians(80f + 5f * own);

        /// <summary>The body lies toward the hill, the skis only a little, rad against the snow (left).</summary>
        public const float FallRollRad = -38f * math.PI / 180f, FallEdgeRad = -15f * math.PI / 180f;

        /// <summary>A skier stands this far inside the edge of the trail. The skis lie across the slope and reach 0.85 m to each side; the lines
        /// of the others end SkiCarrierRules.EdgeMarginM inside the edge.</summary>
        public const float EdgeM = 0.4f;

        /// <summary>The line eases over by one meter in RampPerM, within these lengths (m).</summary>
        public const float RampPerM = 5f, RampMinM = 32f, RampMaxM = 90f;

        /// <summary>A comfortable stop, the start after it (m/s2), and the slowest a skier slides (m/s).</summary>
        public const float BrakeMps2 = 1.8f, GoMps2 = 1.5f, CreepMps = 0.5f;

        /// <summary>The skis turn across the slope over the last meters before the stop and back over the first ones after it.</summary>
        public const float TurnInM = 4.5f, TurnOutM = 4f;

        /// <summary>The body rises out of the ski stance over this much before the stop, and sinks into it after it (m).</summary>
        private const float RiseInM = 1.2f, RiseOutM = 1f;

        /// <summary>A group stands above each other: this far apart, this many at most.</summary>
        public const float SlotM = 2.2f;
        public const int Slots = 5;

        /// <summary>The least and the longest time anybody stands (s of movement).</summary>
        public const float MinStandS = 4f, MaxStandS = 40f;

        /// <summary>The stop at arc <paramref name="s"/> and offset <paramref name="off"/> for a skier whose line is free from arc
        /// <paramref name="fromS"/> on. False: too little room to ease over.</summary>
        public static bool Plan(in SkiLine line, float usableHalfM, float fromS, float s, float off, float brake, out SkiStop stop)
        {
            float far = math.abs(off - line.LaneFrac * usableHalfM) + 0.5f * line.AmpFrac * usableHalfM;
            float ramp = math.clamp(RampPerM * far, RampMinM, RampMaxM), room = s - fromS;
            stop = default;
            if (room < RampMinM || room < 0.7f * ramp)
                return false;
            stop = new SkiStop { S = s, Off = off, In = math.min(ramp, room), Out = ramp, Brake = brake };
            return true;
        }

        /// <summary>How far the line is over at the stop: 0 on its own line, 1 at the stop.</summary>
        public static float Share(in SkiStop p, float s) => SkierClear.Smooth(1f - (s < p.S ? (p.S - s) / p.In : (s - p.S) / p.Out));

        /// <summary>The offset near the stop. The line eases to the edge as it runs there, so a trail that gets narrower keeps it inside.</summary>
        public static float Lateral(in SkiStop p, float s, float own, float usableHalfM) =>
            math.lerp(own, math.sign(p.Off) * (usableHalfM + SkiCarrierRules.EdgeMarginM - EdgeM), Share(p, s));

        /// <summary>Nothing that others keep clear of stands on the way over and back.</summary>
        public static bool WayFree(ClearSection[] things, in SkiStop p)
        {
            foreach (ClearSection c in things)
                if (c.A < p.S + p.Out && c.B > p.S - p.In)
                    return false;
            return true;
        }

        /// <summary>The speed: down to a creep at the stop, and up again after it.</summary>
        public static float Speed(in SkiStop p, float s, float v)
        {
            float d = s - p.S;
            return math.min(v, math.sqrt(CreepMps * CreepMps + 2f * (d < 0f ? -d * p.Brake : d * GoMps2)));
        }

        /// <summary>0 = it skis, 1 = the skis are across the slope.</summary>
        public static float Across(in SkiStop p, float s) => p.Any ? SkierClear.Smooth(1f - (s < p.S ? (p.S - s) / TurnInM : (s - p.S) / TurnOutM)) : 0f;

        /// <summary>0 = the ski stance, 1 = it stands upright.</summary>
        public static float Upright(in SkiStop p, float s) => p.Any ? SkierClear.Smooth(1f - (s < p.S ? (p.S - s) / RiseInM : (s - p.S) / RiseOutM)) : 0f;

        /// <summary>The skis' turn at the stop, rad, right positive: toward the middle of the trail, 68 to 84 deg.</summary>
        public static float YawRad(in SkiStop p, float own) => -math.sign(p.Off) * math.radians(76f + 8f * own);

        /// <summary>A plan heading turned by <paramref name="yaw"/> to the right.</summary>
        public static float2 Turned(float2 heading, float yaw)
        {
            math.sincos(yaw, out float s, out float c);
            return heading * c + new float2(heading.y, -heading.x) * s;
        }

        /// <summary>About when a skier is at the stop, s from now: its turns make the way longer, and braking takes the last part twice as
        /// long.</summary>
        public static float EtaS(in SkiLine line, float usableHalfM, float fromS, float s)
        {
            float v = math.max(SkiCarrierRules.GlideSpeedMps, line.SpeedMps), k = 2f * math.PI / math.max(1f, line.WaveM);
            float side = k * line.AmpFrac * usableHalfM, longer = side * side;
            float way = 0.25f * (1f + math.sqrt(1f + longer)) + 0.5f * math.sqrt(1f + 0.5f * longer);   // the length of a wave, by five points
            return math.max(0f, s - fromS) * way / v + 0.5f * v / BrakeMps2;
        }

        /// <summary>The arc of slot <paramref name="slot"/> of a group: the first one stands lowest, so nobody passes the others.</summary>
        public static float SlotS(float spotS, int slot) => spotS - slot * SlotM;
    }
}
