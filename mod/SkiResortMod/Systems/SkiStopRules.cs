// SkiStopRules: a skier who stops at the side of a trail for a moment. The stop is a place on the run; the line eases over to it, the skier
// brakes, turns the skis across the slope, stands, and eases back. Line, speed and body are pure functions of the arc, so nothing jumps.
// Where a stop may be: SkiRestSpots (a worker). Who stops, and how long: SkiCarrierSystem.Rest.cs. Nothing is saved.
// Pure, Burst-safe. Gate: tests/TrailBatch TB-RS. Engine notes: EngineNotes/SkiStopRules.md

using System.Collections.Generic;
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
        public float Edge;         // it stands this far inside the edge, m

        public bool Any => In > 0f;
    }

    /// <summary>One skier on its way to a group, for SkiStopRules.Give.</summary>
    public struct RestComer
    {
        public SkiLine Line;
        public SkiPath Path;
        public float S, EaseM, EaseSlope, EaseS;
        public bool Falls;

        // the answer
        public SkiStop At;         // Any false: it does not stop
        public int Slot;          // below 0: no answer yet
        public float InS;          // it comes there in this many seconds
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
            if (room < RampMinM || room < 0.7f * ramp || brake < LeastBrake(line, room))
                return false;
            stop = new SkiStop { S = s, Off = off, In = math.min(ramp, room), Out = ramp, Brake = brake, Edge = EdgeM };
            return true;
        }

        /// <summary>How far the line is over at the stop: 0 on its own line, 1 at the stop.</summary>
        public static float Share(in SkiStop p, float s) => SkierClear.Smooth(1f - (s < p.S ? (p.S - s) / p.In : (s - p.S) / p.Out));

        /// <summary>The offset near the stop. The line eases to the edge as it runs there, so a trail that gets narrower keeps it inside.</summary>
        public static float Lateral(in SkiStop p, float s, float own, float usableHalfM) =>
            math.lerp(own, math.sign(p.Off) * (usableHalfM + SkiCarrierRules.EdgeMarginM - p.Edge), Share(p, s));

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

        /// <summary>This far before the lowest slot a skier gets its slot, in the order in which they come there (m): before any of them eases
        /// over.</summary>
        public const float GateM = RampMaxM + SlotM * (Slots - 1) + 12f;

        /// <summary>The next one comes at least this much after the one below it. For that it brakes earlier and softer, down to this.</summary>
        public const float ApartS = 1f, SoftBrakeMps2 = 0.6f;

        /// <summary>The softest brake that needs no jump in speed at the start (m/s2).</summary>
        private static float LeastBrake(in SkiLine line, float roomM) => 1.05f * line.SpeedMps * line.SpeedMps / (2f * math.max(1f, roomM));

        /// <summary>How long a skier takes from arc <paramref name="s"/> to its stop (s), along its own line, in steps of 3 m and less.</summary>
        public static float TimeTo<TSpine, T>(ref TSpine spine, ref T things, in RestComer c, in SkiStop stop) where TSpine : ISpineSource where T : struct, IClearSource
        {
            float s = c.S, time = 0f;
            float2 p = PointAt(ref spine, ref things, c, stop, s);
            while (s < stop.S - 1e-3f)
            {
                float next = math.min(stop.S, s + math.clamp(0.25f * (stop.S - s), 0.1f, 3f)), mid = 0.5f * (s + next);
                float2 q = PointAt(ref spine, ref things, c, stop, next);
                time += math.distance(p, q) / Speed(stop, mid, SkiCarrierRules.SpeedAt(c.Line, c.Path, mid));
                p = q;
                s = next;
            }
            return time;
        }

        private static float2 PointAt<TSpine, T>(ref TSpine spine, ref T things, in RestComer c, in SkiStop stop, float s) where TSpine : ISpineSource where T : struct, IClearSource
        {
            ClearNear near = SkierClear.Near(ref things, c.Line, c.Path, s);
            near.EaseM = c.EaseM;
            near.EaseSlope = c.EaseSlope;
            near.EaseS = c.EaseS;
            near.Stop = stop;
            return SkiCarrierRules.Point(ref spine, c.Line, c.Path, s, near);
        }

        /// <summary>The skier <paramref name="who"/> of <paramref name="comers"/> is at the gate and gets its slot. Who comes to the group before it
        /// gets one first, also from farther away: the slots fill from the lowest up in the order in which they are reached, and nobody skis
        /// through one who stands. <paramref name="taken"/>: the slots given so far. <paramref name="lastInS"/>: when the last of those comes, s
        /// from now. <paramref name="latestS"/>: who comes later than this does not stop.</summary>
        public static void Give<TSpine, T>(ref TSpine spine, ref T things, List<RestComer> comers, int who, float spotS, int side, ref int taken, ref float lastInS, float latestS)
            where TSpine : ISpineSource where T : struct, IClearSource
        {
            for (;;)
            {
                RestComer own = comers[who];
                own.Slot = taken;
                if (!Try(ref spine, ref things, ref own, spotS, side))
                {
                    comers[who] = own;
                    return;
                }
                int first = who;
                RestComer next = own;
                for (int i = 0; i < comers.Count; i++)
                {
                    RestComer c = comers[i];
                    if (i == who || c.Slot >= 0 || spotS - c.S > own.InS * math.max(1f, c.Line.SpeedMps))
                        continue;   // it has its answer, or it is too far away to come first
                    c.Slot = taken;
                    if (Try(ref spine, ref things, ref c, spotS, side) && c.InS < next.InS)
                    {
                        first = i;
                        next = c;
                    }
                }
                float least = math.max(SoftBrakeMps2, LeastBrake(next.Line, next.At.S - math.max(next.S, next.Path.SStart)));
                while (next.InS < lastInS + ApartS && next.At.Brake > least)
                {
                    next.At.Brake = math.max(least, 0.8f * next.At.Brake);
                    next.InS = TimeTo(ref spine, ref things, next, next.At);
                }
                if (taken >= Slots || next.InS < lastInS + ApartS || next.InS > latestS)
                    next.At = default;
                else
                {
                    taken++;
                    lastInS = next.InS;
                }
                comers[first] = next;
                if (first == who)
                    return;
            }
        }

        private static bool Try<TSpine, T>(ref TSpine spine, ref T things, ref RestComer c, float spotS, int side) where TSpine : ISpineSource where T : struct, IClearSource
        {
            float s = SlotS(spotS, c.Slot);
            spine.Sample(s, out _, out _, out float half);
            if (!Plan(c.Line, SkiCarrierRules.UsableHalfWidth(half), math.max(c.S, c.Path.SStart), s, side * (half - EdgeM), c.Falls ? FallBrakeMps2 : BrakeMps2, out c.At))
                return false;
            c.InS = TimeTo(ref spine, ref things, c, c.At);
            return true;
        }

        /// <summary>A stop on a line that changed under the skier: it stays where it is, <paramref name="beside"/> the middle of the trail, and
        /// eases from there to its line. False: too little trail is left.</summary>
        public static bool Moved(ref SkiStop p, in SkiLine line, in SkiPath path, float oldS, float s, float beside, float halfM)
        {
            float to = p.S - oldS, usable = SkiCarrierRules.UsableHalfWidth(halfM), own = SkiCarrierRules.Lateral(line, path, s, usable);
            p.S = s + to;
            p.Out = math.min(math.clamp(RampPerM * math.abs(beside - own), RampMinM, RampMaxM), path.SEnd - p.S - 1f);
            if (p.Out < 0.5f * RampMinM)
                return false;
            float share = Share(p, s);
            p.Edge = halfM - math.sign(p.Off) * (beside - (1f - share) * own) / math.max(0.1f, share);
            return true;
        }
    }
}
