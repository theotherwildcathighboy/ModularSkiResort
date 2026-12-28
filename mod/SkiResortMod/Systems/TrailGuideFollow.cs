// A stroke that runs along the suggested line of the trail tool lies on it (Snapping on). Pure; the tool feeds it the cursor.
//   * Caught: the cursor stays within CatchM of the line for ProgressM of way along it. The strayed part of the stroke is put on the line.
//   * Let go: the cursor is more than LetGoM away. After that the stroke is caught again only from half the distance.
//   * The other way along the line, or across it, never catches: there is no way along the line then.
//   * The place on the line moves about as far as the cursor does, so the stroke never jumps over a loop.
// Engine notes: EngineNotes/TrailStrokeToolSystem.Guide.md. Tests: tests/TrailBatch/TrailGuide.cs (TB-GF*).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed class TrailGuideFollow
    {
        public const float CatchM = 10f, LetGoM = 16f, ProgressM = 25f;
        private const float OnM = 1f, StepM = 4f;
        // the way along the line for a move of the cursor (more than the move: it may run inside a bend), and for a hand that stands still
        private const float WayShare = 1.5f, WayM = 5f;
        // leaving: the last part of the stroke goes, this many times the distance to the line, so it leaves at a slant
        private const float SlantShare = 1.5f, SlantMaxM = 24f;

        /// <summary>The stroke lies on the line, and its end is AtM along it.</summary>
        public bool On { get; private set; }
        public float AtM { get; private set; }
        /// <summary>The cursor runs near the line. The tool keeps such a line and looks for no new one.</summary>
        public bool Near => On || !float.IsNaN(m_Entry);

        private float m_Entry = float.NaN;   // where along the line the cursor came near it
        private bool m_Left;                 // this stroke has let go of a line
        private float2 m_Cursor;             // of the last move
        private float m_OffM, m_SlantM;      // the cursor's distance to the line, and what a stroke that left it still has to give back

        /// <summary>No stroke, or a new one.</summary>
        public void Begin()
        {
            Reset();
            m_SlantM = 0f;
            m_Left = false;
        }

        /// <summary>The line is gone, or another snap takes the end.</summary>
        public void Reset()
        {
            if (On)
                m_SlantM = SlantShare * math.min(m_OffM, SlantMaxM);
            On = false;
            AtM = 0f;
            m_Entry = float.NaN;
        }

        /// <summary>A stroke that has left the line gives its last part back: it leaves at a slant, not with a step to the cursor. True when
        /// samples went.</summary>
        public bool Slant(List<float3> raw)
        {
            int n = raw.Count;
            while (m_SlantM > 0f && raw.Count > 1)
            {
                m_SlantM -= math.distance(raw[raw.Count - 1].xy, raw[raw.Count - 2].xy);
                raw.RemoveAt(raw.Count - 1);
            }
            m_SlantM = 0f;
            return raw.Count != n;
        }

        /// <summary>One move of the cursor. True: the stroke lies on the line and this call has set its samples; false: the caller adds the
        /// cursor's way as ever.</summary>
        public bool Move(List<float3> raw, float2[] line, float2 cursor, float size)
        {
            if (raw.Count == 0 || line == null || line.Length < 2)
            {
                Reset();
                Slant(raw);
                return false;
            }
            float way = WayShare * (Near ? math.distance(cursor, m_Cursor) : 0f) + WayM;
            m_Cursor = cursor;
            float at, away;
            if (On)
            {
                at = Nearest(line, cursor, AtM, AtM + way, out away);
                m_OffM = away;
                if (away > LetGoM)
                {
                    Reset();
                    Slant(raw);
                    m_Left = true;
                    return false;
                }
                Along(raw, line, at, size);
                return true;
            }
            float near = m_Left ? 0.5f * CatchM : CatchM;
            at = away = float.PositiveInfinity;
            if (Near)
                at = Nearest(line, cursor, AtM - way, AtM + way, out away);
            if (away > near)
            {
                m_Entry = float.NaN;
                at = Nearest(line, cursor, 0f, float.PositiveInfinity, out away);
                if (away > near)
                    return false;
            }
            if (float.IsNaN(m_Entry) || at < m_Entry)
                m_Entry = at;
            AtM = at;
            if (at - m_Entry < ProgressM)
                return false;

            // back over the way near the line to its first sample on the line, or else to its first one, then onto the line at a flat angle
            int keep = raw.Count;
            float from = at, off = float.PositiveInfinity, last = at;
            float2 later = cursor;
            for (int k = raw.Count - 1; k >= 0; k--)
            {
                float2 p = raw[k].xy;
                float a = Nearest(line, p, last - WayShare * math.distance(p, later) - WayM, last + WayM, out float o);
                if (o > CatchM || a > last + OnM)
                    break;   // too far away, or the stroke ran the other way there
                last = a;
                later = p;
                if (o > OnM && off <= OnM)
                    continue;
                keep = k;
                from = a;
                off = o;
            }
            if (keep == raw.Count)
                return false;
            raw.RemoveRange(keep + 1, raw.Count - keep - 1);
            On = true;
            m_OffM = away;
            AtM = math.min(from + 2f * off, Length(line));
            Along(raw, line, at, size);
            return true;
        }

        /// <summary>Samples on the line up to <paramref name="to"/>. The stroke never goes back along it.</summary>
        private void Along(List<float3> raw, float2[] line, float to, float size)
        {
            if (to <= AtM)
                return;
            int n = math.max(1, (int)math.ceil((to - AtM) / StepM));
            for (int i = 0; i <= n; i++)
            {
                float2 p = PointAt(line, math.lerp(AtM, to, i / (float)n));
                TrailRules.AddRaw(raw, p.x, p.y, size);
            }
            AtM = to;
        }

        /// <summary>The place on the line (m along it, from <paramref name="from"/> to <paramref name="to"/>) nearest to p, and its
        /// distance.</summary>
        public static float Nearest(float2[] line, float2 p, float from, float to, out float away)
        {
            from = math.min(from, Length(line) - 0.01f);
            float best = float.PositiveInfinity, at = from, done = 0f;
            for (int i = 1; i < line.Length && done <= to; i++)
            {
                float2 a = line[i - 1], ab = line[i] - a;
                float len = math.length(ab);
                if (done + len >= from && len > 0f)
                {
                    float t = math.clamp(math.dot(p - a, ab) / (len * len), math.saturate((from - done) / len), math.saturate((to - done) / len));
                    float d = math.distancesq(p, a + ab * t);
                    if (d < best)
                    {
                        best = d;
                        at = done + len * t;
                    }
                }
                done += len;
            }
            away = math.sqrt(best);
            return at;
        }

        public static float Length(float2[] line)
        {
            float len = 0f;
            for (int i = 1; i < line.Length; i++)
                len += math.distance(line[i - 1], line[i]);
            return len;
        }

        /// <summary>The stroke with the rest of the line it follows: what a line that continues this one is rated with.</summary>
        public static float2[] WithRest(IReadOnlyList<float3> raw, float2[] line, float atM)
        {
            var way = new List<float2>(raw.Count + line.Length);
            for (int i = 0; i < raw.Count; i++)
                way.Add(raw[i].xy);
            float done = 0f;
            for (int i = 1; i < line.Length; i++)
            {
                done += math.distance(line[i - 1], line[i]);
                if (done > atM + 0.5f)
                    way.Add(line[i]);
            }
            return way.ToArray();
        }

        private static float2 PointAt(float2[] line, float at)
        {
            for (int i = 1; i < line.Length; i++)
            {
                float len = math.distance(line[i - 1], line[i]);
                if (at <= len && len > 0f)
                    return math.lerp(line[i - 1], line[i], math.saturate(at / len));
                at -= len;
            }
            return line[line.Length - 1];
        }
    }
}
