// SnowcatRoute: the timed path of one driving snowcat, from its bay in the grooming shed and back. Pure (Unity.Mathematics only),
// tests/TrailBatch runs it headless (TB-SR). SnowcatNight draws the way; this file drives it.
// SnowcatTrace is the machine as a vehicle: it moves along its own heading and its turns have a least radius, so no route can jump or spin.
// SnowcatRoute holds what it drove, and puts the times on it: the place is a function of the time alone, so a load finds every machine again.
// Engine notes: EngineNotes/SnowcatNight.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Something solid in plan: an oriented rectangle (Axis = its local x, a unit vector).</summary>
    internal struct SnowcatBox
    {
        public float2 Center, Axis, Half;

        private float2 Local(float2 p)
        {
            float2 d = p - Center;
            return new float2(math.dot(d, Axis), math.dot(d, new float2(-Axis.y, Axis.x)));
        }

        public bool Holds(float2 p, float grow) => math.all(math.abs(Local(p)) < Half + grow);

        /// <summary>The corner k (0..3) of the box grown by <paramref name="grow"/>.</summary>
        public float2 Corner(int k, float grow)
        {
            float2 h = Half + grow;
            float2 l = new float2((k & 1) == 0 ? -h.x : h.x, (k & 2) == 0 ? -h.y : h.y);
            return Center + l.x * Axis + l.y * new float2(-Axis.y, Axis.x);
        }

        /// <summary>The part of the line p + s x dir (s from <paramref name="lo"/> to <paramref name="hi"/>) inside the grown box.</summary>
        public bool Cut(float2 p, float2 dir, float grow, ref float lo, ref float hi)
        {
            float2 o = Local(p), d = new float2(math.dot(dir, Axis), math.dot(dir, new float2(-Axis.y, Axis.x))), h = Half + grow;
            for (int k = 0; k < 2; k++)
            {
                if (math.abs(d[k]) < 1e-6f)
                {
                    if (math.abs(o[k]) >= h[k])
                        return false;
                    continue;
                }
                float a = (-h[k] - o[k]) / d[k], b = (h[k] - o[k]) / d[k];
                lo = math.max(lo, math.min(a, b));
                hi = math.min(hi, math.max(a, b));
            }
            return hi > lo;
        }

        public bool Crosses(float2 a, float2 b, float grow)
        {
            float lo = 0f, hi = 1f;
            return Cut(a, b - a, grow, ref lo, ref hi);
        }
    }

    /// <summary>Where a machine is.</summary>
    internal struct SnowcatPlace
    {
        public float2 At;
        public float YawRad;     // of its nose, not wrapped along a route
        public float SpeedMps;
    }

    internal sealed class SnowcatRoute
    {
        /// <summary>Speeding up and braking (m/s2): full speed in 3 s from a stop (GroomerRules.SpeedMps / RampS).</summary>
        public const float AccelMps2 = 1.11f;

        /// <summary>The machine never turns faster than this on its way (25 degrees a second): a half turn takes about 8 s.</summary>
        public const float TurnRadPerS = 0.436f;

        private readonly List<float2> m_At = new List<float2>();
        private readonly List<float> m_Yaw = new List<float>();
        private readonly List<float> m_Cap = new List<float>();     // the most speed at the point (its bend, the apron); 0 = a stop
        private readonly List<float> m_StepM = new List<float>();   // from the point before
        private readonly List<float> m_WaitS = new List<float>();   // instead of a step
        private float[] m_Time = Array.Empty<float>(), m_Speed = Array.Empty<float>();
        private int m_Hint;

        public float LengthM { get; private set; }
        public float DurationS { get; private set; }
        public float CruiseMps { get; private set; }
        public int Count => m_At.Count;

        public void Add(float2 at, float yaw, float stepM, float capMps)
        {
            m_At.Add(at);
            m_Yaw.Add(yaw);
            m_StepM.Add(stepM);
            m_WaitS.Add(0f);
            m_Cap.Add(capMps);
            LengthM += stepM;
        }

        /// <summary>The machine stands for a while at the last point.</summary>
        public void Stand(float seconds)
        {
            int last = m_At.Count - 1;
            m_Cap[last] = 0f;
            Add(m_At[last], m_Yaw[last], 0f, 0f);
            m_WaitS[last + 1] = seconds;
        }

        /// <summary>The machine waits on its way: at the last point before the time <paramref name="t"/>. Returns the point, for
        /// <see cref="Unhold"/>; Drive again after either.</summary>
        public int Hold(float t, float seconds, out float cap)
        {
            At(t);
            int i = m_Hint;
            cap = m_Cap[i];
            m_Cap[i] = 0f;
            m_At.Insert(i + 1, m_At[i]);
            m_Yaw.Insert(i + 1, m_Yaw[i]);
            m_StepM.Insert(i + 1, 0f);
            m_WaitS.Insert(i + 1, seconds);
            m_Cap.Insert(i + 1, 0f);
            return i;
        }

        public void Unhold(int i, float cap)
        {
            m_Cap[i] = cap;
            m_At.RemoveAt(i + 1);
            m_Yaw.RemoveAt(i + 1);
            m_StepM.RemoveAt(i + 1);
            m_WaitS.RemoveAt(i + 1);
            m_Cap.RemoveAt(i + 1);
        }

        /// <summary>It turns on the spot at the last point, in <paramref name="seconds"/>.</summary>
        public void Spot(float turnRad, float seconds)
        {
            Stand(seconds);
            m_Yaw[m_Yaw.Count - 1] += turnRad;
        }

        /// <summary>Forgets the points after the first <paramref name="count"/>.</summary>
        public void Cut(int count, float lengthM, float lastCapMps)
        {
            int more = m_At.Count - count;
            m_At.RemoveRange(count, more);
            m_Yaw.RemoveRange(count, more);
            m_Cap.RemoveRange(count, more);
            m_StepM.RemoveRange(count, more);
            m_WaitS.RemoveRange(count, more);
            m_Cap[count - 1] = lastCapMps;
            LengthM = lengthM;
        }

        public float CapOf(int i) => m_Cap[i];

        public float StepOf(int i) => m_StepM[i];

        /// <summary>Puts another way between the points <paramref name="from"/> and <paramref name="to"/>: it begins and ends in the same
        /// poses. Returns how many points the route is longer.</summary>
        public int Splice(int from, int to, SnowcatRoute piece)
        {
            int n = piece.Count - 1, old = to - from;
            float turns = piece.m_Yaw[n] - m_Yaw[to], cap = m_Cap[to];
            for (int i = to + 1; i < m_Yaw.Count; i++)
                m_Yaw[i] += turns;
            m_Cap[from] = math.min(m_Cap[from], piece.m_Cap[0]);
            void Swap<T>(List<T> mine, List<T> its)
            {
                mine.RemoveRange(from + 1, old);
                mine.InsertRange(from + 1, its.GetRange(1, n));
            }
            Swap(m_At, piece.m_At);
            Swap(m_Yaw, piece.m_Yaw);
            Swap(m_Cap, piece.m_Cap);
            Swap(m_StepM, piece.m_StepM);
            Swap(m_WaitS, piece.m_WaitS);
            m_Cap[from + n] = math.min(m_Cap[from + n], cap);
            LengthM = 0f;
            foreach (float m in m_StepM)
                LengthM += m;
            return n - old;
        }

        public void CapLast(float capMps) => m_Cap[m_Cap.Count - 1] = math.min(m_Cap[m_Cap.Count - 1], capMps);

        public float2 PointOf(int i) => m_At[i];

        public float YawOf(int i) => m_Yaw[i];

        /// <summary>The seconds the route takes at this cruising speed; keeps the times.</summary>
        public float Drive(float cruiseMps)
        {
            int n = m_At.Count;
            if (m_Time.Length != n)
            {
                m_Time = new float[n];
                m_Speed = new float[n];
            }
            m_Hint = 0;
            CruiseMps = cruiseMps;
            if (n == 0)
                return DurationS = 0f;
            m_Speed[0] = 0f;
            for (int i = 1; i < n; i++)
                m_Speed[i] = math.min(math.min(m_Cap[i], cruiseMps), math.sqrt(m_Speed[i - 1] * m_Speed[i - 1] + 2f * AccelMps2 * m_StepM[i]));
            m_Speed[n - 1] = 0f;
            for (int i = n - 2; i >= 0; i--)
                m_Speed[i] = math.min(m_Speed[i], math.sqrt(m_Speed[i + 1] * m_Speed[i + 1] + 2f * AccelMps2 * m_StepM[i + 1]));
            m_Time[0] = 0f;
            for (int i = 1; i < n; i++)
                m_Time[i] = m_Time[i - 1] + (!(m_StepM[i] > 0f) ? m_WaitS[i]
                                             : FromStopToStop(i) ? 2f * math.sqrt(m_StepM[i] / AccelMps2) : 2f * m_StepM[i] / (m_Speed[i - 1] + m_Speed[i]));
            return DurationS = m_Time[n - 1];
        }

        /// <summary>It stands at both ends of the piece before point i: it speeds up and brakes inside it.</summary>
        private bool FromStopToStop(int i) => m_Speed[i - 1] + m_Speed[i] < 0.1f;

        /// <summary>The place at a time of the drive (0 = it leaves the bay).</summary>
        public SnowcatPlace At(float t)
        {
            int n = m_At.Count;
            if (n == 0)
                return default;
            if (!(t > 0f))
                return new SnowcatPlace { At = m_At[0], YawRad = m_Yaw[0] };
            if (t >= DurationS)
                return new SnowcatPlace { At = m_At[n - 1], YawRad = m_Yaw[n - 1] };
            int i = m_Hint;
            if (!(m_Time[i] <= t && t < m_Time[i + 1]))
            {
                if (i + 2 < n && m_Time[i + 1] <= t && t < m_Time[i + 2])
                    i++;
                else
                {
                    int lo = 0, hi = n - 1;   // m_Time[lo] <= t < m_Time[hi]
                    while (hi - lo > 1)
                    {
                        int mid = (lo + hi) >> 1;
                        if (m_Time[mid] <= t)
                            lo = mid;
                        else
                            hi = mid;
                    }
                    i = lo;
                }
                m_Hint = i;
            }
            float step = m_StepM[i + 1], span = m_Time[i + 1] - m_Time[i], q = t - m_Time[i];
            float v0 = m_Speed[i], accel = span > 0f ? (m_Speed[i + 1] - v0) / span : 0f, way = v0 * q + 0.5f * accel * q * q;
            if (step > 0f && FromStopToStop(i + 1))
            {
                bool first = q < 0.5f * span;
                float left = span - q;
                way = first ? 0.5f * AccelMps2 * q * q : step - 0.5f * AccelMps2 * left * left;
                v0 = AccelMps2 * (first ? q : left);
                accel = 0f;
            }
            float f = step > 0f ? math.saturate(way / step) : span > 0f ? q / span : 0f;   // no step: it stands or turns on the spot
            return new SnowcatPlace
            {
                At = math.lerp(m_At[i], m_At[i + 1], f), YawRad = math.lerp(m_Yaw[i], m_Yaw[i + 1], f), SpeedMps = step > 0f ? v0 + accel * q : 0f,
            };
        }
    }

    /// <summary>The machine while its route is drawn: it only moves along its nose, and its bends change smoothly up to MaxBend.</summary>
    internal sealed class SnowcatTrace
    {
        /// <summary>The tightest bend (1/m): a radius of 3.3 m, a half turn between two lanes.</summary>
        public const float MaxBend = 0.30f;

        /// <summary>The bend changes at most this much a meter: the turn sets in over about 2 m.</summary>
        private const float BendPerM = 0.15f;

        /// <summary>The point it steers for lies this far ahead (m): more than two radii of its tightest turn, so it always gets there. A
        /// nearer point keeps it closer to a line that bends little.</summary>
        public const float AheadM = 8f;

        private const float StepM = 1f;
        private const float KeepStepM = 4f, KeepTurnRad = 0.12f;   // a point is kept after this way or this turn

        public readonly SnowcatRoute Route;
        public float2 At;
        public float YawRad;
        private float m_Bend, m_SinceM, m_SinceYaw, m_Cap;
        private (float2 At, float Yaw, float Bend, int Count, float LengthM, float CapMps) m_Mark;

        /// <summary>Remembers where it is, for <see cref="Back"/>.</summary>
        public void Mark()
        {
            Keep();
            m_Mark = (At, YawRad, m_Bend, Route.Count, Route.LengthM, Route.CapOf(Route.Count - 1));
        }

        /// <summary>Takes back everything since the mark.</summary>
        public void Back()
        {
            Route.Cut(m_Mark.Count, m_Mark.LengthM, m_Mark.CapMps);
            At = m_Mark.At;
            YawRad = m_SinceYaw = m_Mark.Yaw;
            m_Bend = m_Mark.Bend;
            m_SinceM = 0f;
            m_Cap = float.MaxValue;
        }

        /// <summary>The first point since the mark.</summary>
        public int SinceMark()
        {
            Keep();
            return m_Mark.Count;
        }

        public SnowcatTrace(SnowcatRoute route, float2 at, float yaw, float capMps = 0f)
        {
            Route = route;
            At = at;
            YawRad = yaw;
            route.Add(at, yaw, 0f, capMps);
            m_SinceYaw = yaw;
            m_Cap = float.MaxValue;
        }

        public static float2 Dir(float yaw) => new float2(math.sin(yaw), math.cos(yaw));

        public static float Wrap(float a) => a - 2f * math.PI * math.floor((a + math.PI) / (2f * math.PI));

        private void Move(float m, float bend, float capMps)
        {
            float mid = YawRad + 0.5f * bend * m;
            At += Dir(mid) * m;
            YawRad += bend * m;
            float a = math.abs(m);
            m_SinceM += a;
            m_Cap = math.min(m_Cap, math.min(capMps, SnowcatRoute.TurnRadPerS / math.max(1e-3f, math.abs(bend))));
            if (m_SinceM >= KeepStepM || math.abs(YawRad - m_SinceYaw) >= KeepTurnRad)
                Keep();
        }

        /// <summary>Writes the point it is at.</summary>
        private void Keep()
        {
            if (!(m_SinceM > 0f))
                return;
            Route.CapLast(m_Cap);   // the bend counts at both ends of the piece
            Route.Add(At, YawRad, m_SinceM, m_Cap);
            m_SinceM = 0f;
            m_SinceYaw = YawRad;
            m_Cap = float.MaxValue;
        }

        /// <summary>Straight on, or back with a negative way; it stands before and after a way back.</summary>
        public void Straight(float m, float capMps)
        {
            Keep();
            m_Bend = 0f;
            for (float left = math.abs(m); left > 1e-3f; left -= StepM)
                Move(math.sign(m) * math.min(StepM, left), 0f, capMps);
            Keep();
        }

        public void Bend(float m, float bend, float capMps)
        {
            for (float left = m; left > 1e-3f; left -= 0.5f)
                Move(math.min(0.5f, left), bend, capMps);
            m_Bend = bend;
        }

        /// <summary>Writes the last point.</summary>
        public void End() => Keep();

        public void Stand(float seconds)
        {
            Keep();
            Route.Stand(seconds);
            m_Bend = 0f;
        }

        /// <summary>Turns on the spot.</summary>
        public void Spot(float turnRad)
        {
            if (math.abs(turnRad) < 0.02f)
                return;
            Keep();
            Route.Spot(turnRad, math.abs(turnRad) / SnowcatTurnPlan.SpotRadPerS);
            YawRad += turnRad;
            m_SinceYaw = YawRad;
            m_Bend = 0f;
        }

        /// <summary>Follows a line to its end (within about 3 m). Yields after every <paramref name="slice"/> meters.</summary>
        public IEnumerable<int> Follow(List<float2> line, Func<float2, float> capAt, int slice, float ahead = AheadM)
        {
            int n = line.Count;
            if (n == 0)
                yield break;
            int j = 0;
            float along = 0f, lineM = 0f;
            for (int i = 1; i < n; i++)
                lineM += math.distance(line[i - 1], line[i]);
            float2 goal = line[0];
            int most = (int)(2f * lineM + math.distance(At, line[0])) + 200;
            for (int step = 1; step <= most; step++)
            {
                while (j < n - 1 && math.distancesq(goal, At) < ahead * ahead)
                {
                    float seg = math.distance(line[j], line[j + 1]);
                    along += 0.5f;
                    if (along >= seg)
                    {
                        along = 0f;
                        goal = line[++j];
                    }
                    else
                        goal = math.lerp(line[j], line[j + 1], along / seg);
                }
                float2 to = goal - At;
                float d = math.length(to);
                if (j >= n - 1 && (d < 3f || (d < ahead && math.dot(to, Dir(YawRad)) <= 0f)))
                    break;
                float turn = d > 1e-3f ? Wrap(math.atan2(to.x, to.y) - YawRad) : 0f;
                float want = math.abs(turn) >= 0.5f * math.PI ? math.sign(turn) * MaxBend : math.clamp(2f * math.sin(turn) / d, -MaxBend, MaxBend);
                m_Bend += math.clamp(want - m_Bend, -BendPerM * StepM, BendPerM * StepM);
                Move(StepM, m_Bend, capAt(At));
                if (step % slice == 0)
                    yield return step;
            }
        }
    }

    /// <summary>The shortest way from one pose to another with bends of one radius (Dubins): how a machine lines up with its bay.</summary>
    internal static class SnowcatTurn
    {
        public struct Way
        {
            public float3 Bend, LengthM;   // three pieces
            public float TotalM;
        }

        /// <summary>The up to six ways, in <paramref name="ways"/>; the number found.</summary>
        public static int Ways(float2 from, float yaw, float2 to, float toYaw, float radius, Way[] ways)
        {
            // in the plane (z, x) a yaw is the usual angle, and more yaw is a left turn
            float2 d = new float2(to.y - from.y, to.x - from.x) / radius;
            float dist = math.length(d), theta = math.atan2(d.y, d.x);
            float a = Mod(yaw - theta), b = Mod(toYaw - theta);
            float sa = math.sin(a), sb = math.sin(b), ca = math.cos(a), cb = math.cos(b), cab = math.cos(a - b), dd = dist * dist;
            int n = 0;
            float bend = 1f / radius;
            void Take(float t, float p, float q, float k1, float k2, float k3)
            {
                if (!math.isfinite(t + p + q))
                    return;
                var w = new Way { Bend = new float3(k1, k2, k3) * bend, LengthM = new float3(Mod(t), k2 == 0f ? p : Mod(p), Mod(q)) * radius };
                w.TotalM = math.csum(w.LengthM);
                ways[n++] = w;
            }
            float s = 2f + dd - 2f * cab + 2f * dist * (sa - sb);
            if (s >= 0f)
            {
                float v = math.atan2(cb - ca, dist + sa - sb);
                Take(v - a, math.sqrt(s), b - v, 1f, 0f, 1f);
            }
            s = 2f + dd - 2f * cab + 2f * dist * (sb - sa);
            if (s >= 0f)
            {
                float v = math.atan2(ca - cb, dist - sa + sb);
                Take(a - v, math.sqrt(s), v - b, -1f, 0f, -1f);
            }
            s = -2f + dd + 2f * cab + 2f * dist * (sa + sb);
            if (s >= 0f)
            {
                float p = math.sqrt(s), v = math.atan2(-ca - cb, dist + sa + sb) - math.atan2(-2f, p);
                Take(v - a, p, v - b, 1f, 0f, -1f);
            }
            s = -2f + dd + 2f * cab - 2f * dist * (sa + sb);
            if (s >= 0f)
            {
                float p = math.sqrt(s), v = math.atan2(ca + cb, dist - sa - sb) - math.atan2(2f, p);
                Take(a - v, p, b - v, -1f, 0f, 1f);
            }
            s = (6f - dd + 2f * cab + 2f * dist * (sa - sb)) / 8f;
            if (math.abs(s) <= 1f)
            {
                float p = Mod(2f * math.PI - math.acos(s)), t = Mod(a - math.atan2(ca - cb, dist - sa + sb) + 0.5f * p);
                Take(t, p, a - b - t + p, -1f, 1f, -1f);
            }
            s = (6f - dd + 2f * cab + 2f * dist * (sb - sa)) / 8f;
            if (math.abs(s) <= 1f)
            {
                float p = Mod(2f * math.PI - math.acos(s)), t = Mod(-a - math.atan2(ca - cb, dist + sa - sb) + 0.5f * p);
                Take(t, p, Mod(b) - a - t + p, 1f, -1f, 1f);
            }
            return n;
        }

        private static float Mod(float a)
        {
            float m = a - 2f * math.PI * math.floor(a / (2f * math.PI));
            return m > 2f * math.PI - 1e-4f ? 0f : m;
        }
    }
}
