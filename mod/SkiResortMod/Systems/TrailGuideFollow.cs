// A stroke that runs along the suggested line of the trail tool lies on it (Snapping on). Pure; the tool feeds it the cursor.
//   * Caught: the cursor stays within CatchM of the line for ProgressM of way along it. The strayed part of the stroke is put on the line.
//   * Let go: the cursor is more than LetGoM away. After that the stroke is caught again only from half the distance.
//   * The other way along the line, or across it, never catches: there is no way along the line then.
// Engine notes: EngineNotes/TrailStrokeToolSystem.Guide.md. Tests: tests/TrailBatch/TrailGuide.cs (TB-GF*).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed class TrailGuideFollow
    {
        public const float CatchM = 10f, LetGoM = 16f, ProgressM = 25f;
        private const float OnM = 1f, StepM = 4f, LeaveShare = 1.5f;

        /// <summary>The stroke lies on the line, and its end is AtM along it.</summary>
        public bool On { get; private set; }
        public float AtM { get; private set; }
        /// <summary>The cursor runs near the line. The tool keeps such a line and looks for no new one.</summary>
        public bool Near => On || !float.IsNaN(m_Entry);

        private float m_Entry = float.NaN;   // where along the line the cursor came near it
        private bool m_Left;                 // this stroke has let go of a line

        /// <summary>A new stroke.</summary>
        public void Begin()
        {
            Reset();
            m_Left = false;
        }

        /// <summary>The line is gone, or another snap takes the end.</summary>
        public void Reset()
        {
            On = false;
            AtM = 0f;
            m_Entry = float.NaN;
        }

        /// <summary>One move of the cursor. True: the stroke lies on the line and this call has set its samples; false: the caller adds the
        /// cursor's way as ever.</summary>
        public bool Move(List<float3> raw, float2[] line, float2 cursor, float size)
        {
            if (raw.Count == 0 || line == null || line.Length < 2)
            {
                Reset();
                return false;
            }
            float at = Nearest(line, cursor, On ? AtM : 0f, out float away);
            if (On)
            {
                if (away > LetGoM)
                {
                    // the last part goes, so the stroke leaves the line at a slant, not with a step to the side
                    float leave = at - LeaveShare * away;
                    while (raw.Count > 1 && Nearest(line, raw[raw.Count - 1].xy, 0f, out float o) > leave && o <= OnM)
                        raw.RemoveAt(raw.Count - 1);
                    Reset();
                    m_Left = true;
                    return false;
                }
                Along(raw, line, at, size);
                return true;
            }
            if (away > (m_Left ? 0.5f * CatchM : CatchM))
            {
                m_Entry = float.NaN;
                return false;
            }
            if (float.IsNaN(m_Entry) || at < m_Entry)
                m_Entry = at;
            AtM = at;
            if (at - m_Entry < ProgressM)
                return false;

            // back over the way near the line to its first sample on the line, or else to its first one, then onto the line at a flat angle
            int keep = raw.Count - 1;
            float from = Nearest(line, raw[keep].xy, 0f, out float off), last = from;
            for (int k = keep - 1; k >= 0; k--)
            {
                float a = Nearest(line, raw[k].xy, 0f, out float o);
                if (o > CatchM || a > last + OnM)
                    break;   // too far away, or the stroke ran the other way there
                last = a;
                if (o > OnM && off <= OnM)
                    continue;
                keep = k;
                from = a;
                off = o;
            }
            raw.RemoveRange(keep + 1, raw.Count - keep - 1);
            On = true;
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

        /// <summary>The place on the line (m along it, not before <paramref name="from"/>) nearest to p, and its distance.</summary>
        public static float Nearest(float2[] line, float2 p, float from, out float away)
        {
            float best = float.PositiveInfinity, at = from, done = 0f;
            for (int i = 1; i < line.Length; i++)
            {
                float2 a = line[i - 1], ab = line[i] - a;
                float len = math.length(ab);
                if (done + len >= from && len > 0f)
                {
                    float t = math.clamp(math.dot(p - a, ab) / (len * len), math.saturate((from - done) / len), 1f);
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
