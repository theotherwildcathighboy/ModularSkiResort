// SnowcatLane: the room on one trail for a snowcat, and its lines along it: clear of everything that stands there, in wide, smooth swings.
// Pure (Unity.Mathematics only), tests/TrailBatch runs it headless (TB-SC).
// A row crosses the trail every 4 m and knows which offsets are taken. A line wants to stay at its offset; where something stands it
// swings aside at 1 in 8. It stays aside when the next thing comes within about 120 m, so guns along an edge give one line, not a wave.
// Where nothing is free (a trail too narrow) it takes the middle, and the row counts as narrow.
// Engine notes: EngineNotes/SnowcatNight.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class SnowcatLane
    {
        private const float RowM = 4f, StepM = 0.5f;

        /// <summary>The machine keeps clear this far before and behind its middle: half its length and room to swing.</summary>
        private const float AlongM = SnowcatNight.HalfLengthM + 2.5f;

        /// <summary>In a row without a free offset it squeezes through: this much closer to the things and this far over the edge.</summary>
        private const float SqueezeM = 0.45f, OverEdgeM = 1f;

        /// <summary>From a thing in the trail it keeps this much more, where there is room.</summary>
        private const float WideM = 1.5f;

        /// <summary>The cost of a line, per row: a meter off its offset, a taken place, a place near a thing in the trail, off the trail; and a
        /// meter of swing. Swing / Off x 4 m = 60 m: a swing out and back costs as much as staying aside for 120 m.</summary>
        private const float OffCost = 4f, TakenCost = 5000f, WideCost = 110f, OutCost = 800f, SwingCost = 60f;

        /// <summary>Added when the line swings by k steps in one row: 1 in 8 costs nothing more, 1 in 4 and 3 in 8 only in need.</summary>
        private static readonly float[] SteepCost = { 0f, 0f, 200f, 900f };

        /// <summary>The rows before and after a taken place that a swing may use.</summary>
        private const int SwingRows = 32;

        public readonly float LengthM;
        private readonly int m_Rows;
        private readonly float2[] m_Mid, m_Right;
        private readonly float[] m_Width;
        private readonly List<float3>[] m_Taken;   // the offsets from, to (right positive); z = 1: a thing inside the trail
        private readonly bool[] m_Tight, m_Shut;   // it has to squeeze; not even that helps
        private readonly Dictionary<float2, float[]> m_Lines = new Dictionary<float2, float[]>();
        private readonly Dictionary<float2, List<float>> m_Cross = new Dictionary<float2, List<float>>();
        private SnowcatSpace m_Space;

        /// <summary>Rows without a free offset.</summary>
        public int Narrow { get; private set; }

        public SnowcatLane(float2[] pos, float[] width, float[] arc)
        {
            LengthM = arc[arc.Length - 1];
            m_Rows = math.max(2, (int)math.ceil(LengthM / RowM) + 1);
            m_Mid = new float2[m_Rows];
            m_Right = new float2[m_Rows];
            m_Width = new float[m_Rows];
            m_Taken = new List<float3>[m_Rows];
            m_Tight = new bool[m_Rows];
            m_Shut = new bool[m_Rows];
            for (int r = 0; r < m_Rows; r++)
            {
                float s = LengthM * r / (m_Rows - 1);
                int k = TrailRules.SegmentAt(arc, s);
                float seg = arc[k + 1] - arc[k], f = seg > 0f ? (s - arc[k]) / seg : 0f;
                m_Width[r] = math.lerp(width[k], width[k + 1], f);
                m_Mid[r] = math.lerp(pos[k], pos[k + 1], f);
                float2 ahead = TrailRules.PointAt(pos, arc, math.min(LengthM, s + 6f)) - TrailRules.PointAt(pos, arc, math.max(0f, s - 6f));
                float2 dir = math.normalizesafe(ahead, math.normalizesafe(pos[pos.Length - 1] - pos[0], new float2(0f, 1f)));
                m_Right[r] = new float2(dir.y, -dir.x);
            }
        }

        private static float2 DirOf(float2 right) => new float2(-right.y, right.x);

        private float Room(int r) => math.max(0f, 0.5f * m_Width[r] - SnowcatNight.EdgeM) + (m_Tight[r] ? OverEdgeM : 0f);

        private float RowOf(float s) => math.clamp(s / LengthM, 0f, 1f) * (m_Rows - 1);

        public float2 Dir(float s) => DirOf(m_Right[(int)math.round(RowOf(s))]);

        /// <summary>Reads what stands beside and on the trail, and the lifts that run along it.</summary>
        public IEnumerable<int> Read(SnowcatSpace space, List<GroomerCenterline.LiftPiece> lifts, List<SnowcatPipe> pipes)
        {
            m_Space = space;
            float2 lo = float.MaxValue, hi = float.MinValue;
            for (int r = 0; r < m_Rows; r++)
            {
                lo = math.min(lo, m_Mid[r] - 0.5f * m_Width[r] - 12f);
                hi = math.max(hi, m_Mid[r] + 0.5f * m_Width[r] + 12f);
            }
            var near = new List<GroomerCenterline.LiftPiece>();
            foreach (GroomerCenterline.LiftPiece l in lifts)
                if (math.all(math.max(l.A, l.B) + l.HalfM + 5f > lo) && math.all(math.min(l.A, l.B) - l.HalfM - 5f < hi) && math.distancesq(l.A, l.B) > 1f)
                    near.Add(l);
            // in a halfpipe the machine drives along the pipe, whatever the trail does
            foreach (SnowcatPipe p in pipes)
                for (int r = 0; r < m_Rows; r++)
                {
                    float2 d = m_Mid[r] - p.Origin;
                    float at = math.dot(d, p.Axis);
                    if (at < -AlongM || at > p.LengthM + AlongM || math.abs(d.x * p.Axis.y - d.y * p.Axis.x) > 0.5f * (p.WidthM + m_Width[r]))
                        continue;
                    float2 axis = math.dot(p.Axis, DirOf(m_Right[r])) >= 0f ? p.Axis : -p.Axis;
                    m_Right[r] = new float2(axis.y, -axis.x);
                }
            float along = math.cos(math.radians(GroomerCenterline.LiftAlongDeg));
            var found = new List<int>();
            for (int r = 0; r < m_Rows; r++)
            {
                float2 mid = m_Mid[r], right = m_Right[r], dir = DirOf(right);
                float reach = 0.5f * m_Width[r] + OverEdgeM + SnowcatNight.HalfWidthM + SnowcatNight.KeepM;
                foreach (GroomerCenterline.LiftPiece l in near)
                {
                    float2 ab = l.B - l.A;
                    if (math.abs(math.dot(ab, dir)) < along * math.length(ab))
                        continue;   // a crossing: driven straight under
                    float f = math.dot(mid - l.A, dir) / math.dot(ab, dir);
                    if (f < 0f || f > 1f)
                        continue;
                    float y = math.dot(l.A - mid, right) + f * math.dot(ab, right), keep = l.HalfM + SnowcatNight.HalfWidthM + 0.5f;
                    if (math.abs(y) < reach + keep)
                        (m_Taken[r] ??= new List<float3>()).Add(new float3(y - keep, y + keep, 0f));
                }
                float2 span = math.abs(right) * reach + math.abs(dir) * AlongM;
                space.Near(mid - span, mid + span, found);
                foreach (int i in found)
                    if (Across(space[i], mid, dir, right, out float y0, out float y1) && y1 > -reach && y0 < reach)
                        (m_Taken[r] ??= new List<float3>()).Add(new float3(y0 - SnowcatNight.BoxKeepM, y1 + SnowcatNight.BoxKeepM,
                                                                           math.abs(0.5f * (y0 + y1)) < 0.5f * m_Width[r] - 1f ? 1f : 0f));
                m_Tight[r] = m_Taken[r] != null && !AnyFree(r);
                if (m_Tight[r] && !AnyFree(r))
                {
                    m_Shut[r] = true;
                    Narrow++;
                }
                if (r % 8 == 7)
                    yield return r;
            }
        }

        /// <summary>The part across the trail of a box within AlongM of a row.</summary>
        private static bool Across(in SnowcatBox b, float2 mid, float2 dir, float2 right, out float y0, out float y1)
        {
            y0 = float.MaxValue;
            y1 = float.MinValue;
            float2 last = default;
            for (int k = 0; k <= 4; k++)
            {
                float2 c = b.Corner(k == 2 ? 3 : k == 3 ? 2 : k & 3, 0f) - mid;
                var p = new float2(math.dot(c, dir), math.dot(c, right));
                if (math.abs(p.x) <= AlongM)
                {
                    y0 = math.min(y0, p.y);
                    y1 = math.max(y1, p.y);
                }
                for (int side = -1; side <= 1 && k > 0; side += 2)
                {
                    float at = side * AlongM;
                    if ((last.x - at) * (p.x - at) >= 0f)
                        continue;
                    float y = math.lerp(last.y, p.y, (at - last.x) / (p.x - last.x));
                    y0 = math.min(y0, y);
                    y1 = math.max(y1, y);
                }
                last = p;
            }
            return y1 >= y0;
        }

        private bool TakenAt(int r, float y)
        {
            float in0 = 1e-3f + (m_Tight[r] ? SqueezeM : 0f);
            if (m_Taken[r] != null)
                foreach (float3 t in m_Taken[r])
                    if (y > t.x + in0 && y < t.y - in0)
                        return true;
            return false;
        }

        private bool AnyFree(int r)
        {
            int n = (int)(Room(r) / StepM);
            for (int j = -n; j <= n; j++)
                if (!TakenAt(r, j * StepM))
                    return true;
            return false;
        }

        private float Want(int r, float share, float shift)
        {
            float room = Room(r);
            return m_Shut[r] ? 0f : math.clamp(share * m_Width[r] + shift, -room, room);
        }

        /// <summary>What it costs to be at an offset of a row.</summary>
        private float CostAt(int r, float y, float want)
        {
            float cost = OffCost * math.abs(y - want), room = Room(r);
            if (m_Shut[r])
                return 10f * cost;
            if (math.abs(y) > room + 1e-3f)
                cost += OutCost * (1f + math.abs(y) - room);
            float worst = 0f;
            if (m_Taken[r] != null)
                foreach (float3 t in m_Taken[r])
                {
                    float gap = math.max(t.x - y, y - t.y) + (m_Tight[r] ? SqueezeM : 0f);   // negative: inside
                    if (gap < -1e-3f)
                        worst = TakenCost;
                    else if (t.z > 0f && gap < WideM)
                        worst = math.max(worst, WideCost * (1f - gap / WideM));
                }
            return cost + worst;
        }

        /// <summary>Makes the line at an offset (a share of the width plus meters, right of rising arcs). Once a night.</summary>
        public IEnumerable<int> Draw(float share, float shift)
        {
            var key = new float2(share, shift);
            if (m_Lines.ContainsKey(key))
                yield break;
            var line = new float[m_Rows];
            var stop = new bool[m_Rows];
            for (int r = 0; r < m_Rows; r++)
            {
                line[r] = Want(r, share, shift);
                stop[r] = m_Shut[r] || (m_Taken[r] != null && CostAt(r, line[r], line[r]) > 1f);
            }
            yield return 0;
            for (int r = 0; r < m_Rows; r++)
            {
                if (!stop[r])
                    continue;
                int a = math.max(0, r - SwingRows), last = r;
                for (int k = r + 1; k < m_Rows && k <= last + 2 * SwingRows; k++)
                    if (stop[k])
                        last = k;
                int b = math.min(m_Rows - 1, last + SwingRows);
                foreach (int s in Swing(line, a, b))
                    yield return s;
                r = last;
            }
            // two things on different sides, too close for a swing: it stops between them and drives across
            var cross = new List<float>();
            for (int r = 1; r < m_Rows - 1; r++)
            {
                if (m_Shut[r] || !TakenAt(r, line[r]))
                    continue;
                int a = r - 1;
                while (r < m_Rows - 1 && !m_Shut[r] && TakenAt(r, line[r]))
                    r++;
                if (!m_Shut[a] && !TakenAt(r, line[r]) && Crossing(a, r, line[a], line[r], out float s))
                {
                    cross.Add(s);
                    for (int k = a + 1; k < r; k++)
                        line[k] = k <= RowOf(s) ? line[a] : line[r];
                }
                yield return r;
            }
            m_Cross[key] = cross;
            m_Lines[key] = line;
        }

        /// <summary>Where the machine can go across from one offset to another between two rows, with a turn on the spot at both.</summary>
        private bool Crossing(int a, int b, float y0, float y1, out float s)
        {
            float row = LengthM / (m_Rows - 1);
            a = math.max(0, a - 1);
            b = math.min(m_Rows - 1, b + 1);
            for (s = a * row; s <= b * row; s += 0.5f)
            {
                float2 right = m_Right[(int)math.round(s / row)], dir = DirOf(right);
                float4 way = new float4(PointAt(s, y0), PointAt(s, y1));
                bool Free(float from, float to, float y) => !(to - from > 0.1f) || !m_Space.Hits(new SnowcatBox
                {
                    Center = 0.5f * (PointAt(from, y) + PointAt(to, y)), Axis = dir, Half = new float2(0.5f * (to - from) + SnowcatNight.HalfLengthM, SnowcatNight.HalfWidthM + 0.15f),
                }, true);
                if (Free(a * row, s, y0) && Free(s, b * row, y1) && !m_Space.Hits(new SnowcatBox
                    {
                        Center = 0.5f * (way.xy + way.zw), Axis = right, Half = new float2(0.5f * math.distance(way.xy, way.zw) + 5.5f, 5.5f),
                    }, true))
                    return true;
            }
            return false;
        }

        /// <summary>The first place after <paramref name="from"/> toward <paramref name="to"/> where the line goes across; NaN = none.</summary>
        public float NextCross(float from, float to, float share, float shift)
        {
            float next = float.NaN;
            foreach (float s in m_Cross[new float2(share, shift)])
                if ((s - from) * (to - s) > 0f && !(math.abs(s - from) >= math.abs(next - from)))
                    next = s;
            return next;
        }

        /// <summary>The point at an arc length and an offset (right of rising arcs).</summary>
        private float2 PointAt(float s, float y)
        {
            float at = RowOf(s);
            int r = math.min(m_Rows - 2, (int)at);
            return math.lerp(m_Mid[r] + y * m_Right[r], m_Mid[r + 1] + y * m_Right[r + 1], at - r);
        }

        private float[] m_Best = new float[0], m_Next = new float[0];
        private sbyte[] m_From = new sbyte[0];

        /// <summary>The cheapest line over the rows a..b, from what the rows want (in <paramref name="line"/>).</summary>
        private IEnumerable<int> Swing(float[] line, int a, int b)
        {
            float most = 0f;
            for (int r = a; r <= b; r++)
                most = math.max(most, Room(r));
            int half = (int)math.ceil(most / StepM), n = 2 * half + 1, rows = b - a + 1;
            if (m_Best.Length < n)
            {
                m_Best = new float[n];
                m_Next = new float[n];
            }
            if (m_From.Length < n * rows)
                m_From = new sbyte[n * rows];
            var wants = new float[rows];
            Array.Copy(line, a, wants, 0, rows);
            // the ends stay where the line is outside the window
            for (int j = 0; j < n; j++)
                m_Best[j] = CostAt(a, (j - half) * StepM, wants[0]) + (a > 0 ? SwingCost * math.abs((j - half) * StepM - wants[0]) : 0f);
            for (int r = 1; r < rows; r++)
            {
                for (int j = 0; j < n; j++)
                {
                    float least = m_Best[j];
                    int from = 0;
                    for (int k = 1; k <= 3; k++)
                    {
                        float add = SwingCost * StepM * k + SteepCost[k];
                        if (j - k >= 0 && m_Best[j - k] + add < least)
                        {
                            least = m_Best[j - k] + add;
                            from = -k;
                        }
                        if (j + k < n && m_Best[j + k] + add < least)
                        {
                            least = m_Best[j + k] + add;
                            from = k;
                        }
                    }
                    m_From[r * n + j] = (sbyte)from;
                    m_Next[j] = least + CostAt(a + r, (j - half) * StepM, wants[r]);
                }
                (m_Best, m_Next) = (m_Next, m_Best);
                if (r % 4 == 0)
                    yield return r;
            }
            int at = 0;
            float end = float.PositiveInfinity;
            for (int j = 0; j < n; j++)
            {
                float cost = m_Best[j] + (b < m_Rows - 1 ? SwingCost * math.abs((j - half) * StepM - wants[rows - 1]) : 0f);
                if (cost < end)
                {
                    end = cost;
                    at = j;
                }
            }
            for (int r = rows - 1; r >= 0; r--)
            {
                float y = (at - half) * StepM;
                // off the grid of half meters where nothing stands
                line[a + r] = math.abs(y - wants[r]) <= StepM && (m_Taken[a + r] == null || !TakenAt(a + r, wants[r])) ? wants[r] : y;
                if (r > 0)
                    at += m_From[r * n + at];
            }
            // round the corners where that takes no taken place
            for (int pass = 0; pass < 3; pass++)
            {
                float before = line[a];
                for (int r = a + 1; r < b; r++)
                {
                    float y = 0.25f * before + 0.5f * line[r] + 0.25f * line[r + 1];
                    before = line[r];
                    if (!TakenAt(r, y) || TakenAt(r, line[r]))
                        line[r] = y;
                }
            }
            yield return rows;
        }

        /// <summary>The offset of a drawn line at an arc length.</summary>
        public float Offset(float s, float share, float shift)
        {
            float[] line = m_Lines[new float2(share, shift)];
            float at = RowOf(s);
            int r = math.min(m_Rows - 2, (int)at);
            return math.lerp(line[r], line[r + 1], at - r);
        }

        public float2 Point(float s, float share, float shift)
        {
            float[] line = m_Lines[new float2(share, shift)];
            float at = RowOf(s);
            int r = math.min(m_Rows - 2, (int)at);
            return math.lerp(m_Mid[r] + line[r] * m_Right[r], m_Mid[r + 1] + line[r + 1] * m_Right[r + 1], at - r);
        }

        /// <summary>No room at all across the trail here (a station over its whole width).</summary>
        public bool Shut(float s) => m_Shut[(int)math.round(RowOf(s))];

        // ---------------------------------------------------------------------------------------- the machines without a shed

        /// <summary>The drive of a machine that works on one trail or cat track (GroomerCenterline), led clear of what stands there. It turns
        /// on the spot at both ends, so they move in until there is room. The same path when nothing is in its way.</summary>
        public static GroomerPath Around(GroomerPath path, SnowcatSpace space, List<GroomerCenterline.LiftPiece> lifts, List<SnowcatPipe> pipes, out int narrow)
        {
            narrow = 0;
            float2[] p = path.Points;
            var width = new float[p.Length];
            for (int i = 0; i < p.Length; i++)
                width[i] = path.WidthM;
            var lane = new SnowcatLane(p, width, TrailRules.Arc(p));
            foreach (int _ in lane.Read(space, lifts, pipes))
            {
            }
            foreach (int _ in lane.Draw(0f, 0f))
            {
            }
            narrow = lane.Narrow;
            const float turnM = 5.4f, step = 2f;
            float a = 0f, b = lane.LengthM, most = math.min(60f, 0.5f * (lane.LengthM - GroomerCenterline.MinPathLengthM));
            while (a < most && space.Holds(lane.Point(a, 0f, 0f), turnM))
                a += step;
            while (lane.LengthM - b < most && space.Holds(lane.Point(b, 0f, 0f), turnM))
                b -= step;
            bool moved = a > 0f || b < lane.LengthM;
            foreach (float y in lane.m_Lines[default])
                moved |= math.abs(y) > 0.01f;
            if (!moved)
                return path;
            int n = math.max(2, (int)math.round((b - a) / path.StepM) + 1);
            var to = new List<float2>(n);
            for (int i = 0; i < n; i++)
                to.Add(lane.Point(math.lerp(a, b, (float)i / (n - 1)), 0f, 0f));
            return GroomerCenterline.Even(to, path.WidthM);
        }
    }
}
