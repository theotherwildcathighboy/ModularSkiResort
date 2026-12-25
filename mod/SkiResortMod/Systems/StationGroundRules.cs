// The snowcat's work at a lift station. The groomed surface keeps off the station's solid ground only (floor, pad, walls) and, where a
// groomed trail connects to the station by the riders' own reach, runs on from that trail to it. A look only: no hectares, cost or save.
// Pure: System + Unity.Mathematics. Linked into tests/TrailBatch (TB-SG*).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A station's solid ground in plan: a turned rectangle.</summary>
    public struct StationGround
    {
        public float2 Center, AxisX, AxisZ, Half;
        /// <summary>The station's middle (its transform) and ground height.</summary>
        public float2 Origin;
        public float Y;
        public bool IsBase;

        /// <summary>Signed distance from <paramref name="q"/> to the rectangle (m), negative inside.</summary>
        public float Distance(float2 q)
        {
            float2 r = q - Center;
            float2 d = math.abs(new float2(math.dot(r, AxisX), math.dot(r, AxisZ))) - Half;
            return math.length(math.max(d, 0f)) + math.min(math.cmax(d), 0f);
        }

        /// <summary>The circle around <see cref="Center"/> that holds the rectangle.</summary>
        public float Radius => math.length(Half);
    }

    /// <summary>The steep banks around one station (a leveled pad's cut or fill), which no sheet covers. The game draws a pad's bank
    /// sharper than the heights we can read (3.5 m texels; the camera's height cascades are finer), so a sheet laid over it is pierced.
    /// A grid of the grade, widened by one cell, sampled once per sheet build. A bank is steeper than the sheet's own run
    /// (SheetGrade): a steep trail keeps its snow.</summary>
    internal sealed class StationBank
    {
        public const float CellM = 2f;
        public const float BankGrade = 0.7f;   // 35 degrees as read: under the snowcat's 40, for the smoothing of the read heights
        public const float BankReachM = 24f;   // from the station's ground: beyond it a sheet lies as everywhere
        private const float FieldM = 15f;      // meters of field per unit of grade: the outline's zero and its soft edge
        // the limit over a sheet's own grade. A ratio, not a sum: the read slope of an even face scatters in proportion to it.
        public const float OwnGradeFactor = 1.25f;

        private readonly StationGround m_Ground;
        private readonly float2 m_Min;
        private readonly int m_N;
        private readonly float[] m_Grade;

        /// <summary><paramref name="heights"/>: the terrain's height at each plan point.</summary>
        public StationBank(in StationGround ground, System.Func<float2[], float[]> heights)
        {
            m_Ground = ground;
            float half = ground.Radius + BankReachM + 2f * CellM;
            m_N = (int)math.ceil(2f * half / CellM) + 1;
            m_Min = ground.Center - half;
            var at = new float2[m_N * m_N];
            for (int i = 0; i < at.Length; i++)
                at[i] = m_Min + CellM * new float2(i % m_N, i / m_N);
            float[] y = heights(at);
            var raw = new float[at.Length];
            for (int z = 1; z + 1 < m_N; z++)
                for (int x = 1; x + 1 < m_N; x++)
                {
                    int i = z * m_N + x;
                    raw[i] = math.length(new float2(y[i + 1] - y[i - 1], y[i + m_N] - y[i - m_N])) / (2f * CellM);
                }
            m_Grade = new float[at.Length];
            for (int z = 1; z + 1 < m_N; z++)
                for (int x = 1; x + 1 < m_N; x++)
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                            m_Grade[z * m_N + x] = math.max(m_Grade[z * m_N + x], raw[(z + dz) * m_N + x + dx]);
        }

        /// <summary>Negative on a bank (no sheet), positive beside it, large away from the station. <paramref name="own"/> gives the
        /// sheet's own grade there.</summary>
        public float Field(float2 q, SheetGrade own)
        {
            float2 g = (q - m_Min) / CellM;
            if (math.any(g < 0f) || math.any(g >= m_N - 1))
                return 1e6f;
            int x = (int)g.x, z = (int)g.y, i = z * m_N + x;
            float2 f = g - new float2(x, z);
            float grade = math.lerp(math.lerp(m_Grade[i], m_Grade[i + 1], f.x), math.lerp(m_Grade[i + m_N], m_Grade[i + m_N + 1], f.x), f.y);
            float limit = math.max(BankGrade, OwnGradeFactor * own.At(q));
            return math.max((limit - grade) * FieldM, m_Ground.Distance(q) - BankReachM);
        }
    }

    /// <summary>A sheet's long profile: the grade of its spine over SpanM around the arc nearest to a point.</summary>
    internal sealed class SheetGrade
    {
        private const float StepM = 4f, SpanM = 30f;
        private readonly float2[] m_At;
        private readonly float[] m_Grade;

        public SheetGrade(TrailShape sheet, System.Func<float2[], float[]> heights)
        {
            float[] arc = TrailRules.Arc(sheet.Pos);
            float len = arc[arc.Length - 1];
            int n = math.max(2, (int)math.ceil(len / StepM) + 1);
            float step = len / (n - 1);
            m_At = new float2[n];
            for (int i = 0; i < n; i++)
                m_At[i] = TrailRules.PointAt(sheet.Pos, arc, i * step);
            float[] y = heights(m_At);
            m_Grade = new float[n];
            int half = math.max(1, (int)math.round(0.5f * SpanM / math.max(step, 0.1f)));
            for (int i = 0; i < n; i++)
            {
                int a = math.max(0, i - half), b = math.min(n - 1, i + half);
                m_Grade[i] = math.abs(y[b] - y[a]) / math.max((b - a) * step, 0.1f);
            }
        }

        public float At(float2 q)
        {
            int best = 0;
            for (int i = 1; i < m_At.Length; i++)
                if (math.distancesq(q, m_At[i]) < math.distancesq(q, m_At[best]))
                    best = i;
            return m_Grade[best];
        }
    }

    internal static class StationGroundRules
    {
        public const float PatchUnderM = 4f;      // a patch starts this far behind the trail's spine point
        public const float PatchMaxGrade = 0.84f; // about 40 degrees: a snowcat grooms no steeper way to a station
        private const float UnknownHalfM = 12f;

        // prefab-local x0, x1, z0, z1 of the floor, pad and walls per lift type (SkiCatalog.Lifts order), base then top, from the station
        // build scripts (lift_terminal.py, lift_terminal_detach.py, tram_station.py); the T-bar's from its manifests' bounds. Line side is -z.
        private static readonly float4[] s_Ground =
        {
            new float4(-3.8f, 4f, -5.5f, 8.6f),       new float4(-3.2f, 5.6f, -5.1f, 5.7f),
            new float4(-4.5f, 4.5f, -11.1f, 14f),     new float4(-4.5f, 4.5f, -12.1f, 10f),
            new float4(-6.25f, 6.25f, -11.1f, 14.35f), new float4(-6.25f, 6.25f, -12.1f, 10.35f),
            new float4(-8f, 16f, -12f, 12f),          new float4(-6f, 6f, -12f, 11.6f),
            new float4(-5.7f, 3.6f, -3.5f, 3.7f),     new float4(-5.05f, 2f, -2.55f, 4.5f),
        };

        /// <summary><paramref name="axis"/> = StationAlign.Axis (the station's local -z in plan).</summary>
        public static StationGround Of(int liftType, bool isBase, float2 origin, float y, float2 axis)
        {
            int row = liftType * 2 + (isBase ? 0 : 1);
            float4 g = liftType >= 0 && row < s_Ground.Length ? s_Ground[row] : new float4(-UnknownHalfM, UnknownHalfM, -UnknownHalfM, UnknownHalfM);
            float l = math.length(axis);
            float2 z = l > 1e-6f ? -axis / l : new float2(0f, 1f), x = new float2(z.y, -z.x);
            return new StationGround
            {
                Center = origin + x * (0.5f * (g.x + g.y)) + z * (0.5f * (g.z + g.w)),
                AxisX = x, AxisZ = z, Half = new float2(0.5f * (g.y - g.x), 0.5f * (g.w - g.z)),
                Origin = origin, Y = y, IsBase = isBase,
            };
        }

        /// <summary>Where a sheet draws near these stations: off their solid ground and off the banks beside it. Null with none.
        /// The result reads its own copies only (a worker thread may call it).</summary>
        public static System.Func<float2, float> Clip(StationGround[] near, TrailShape sheet, System.Func<float2[], float[]> heights)
        {
            if (near == null || near.Length == 0)
                return null;
            var banks = new StationBank[near.Length];
            for (int i = 0; i < near.Length; i++)
                banks[i] = new StationBank(near[i], heights);
            var own = new SheetGrade(sheet, heights);
            return q =>
            {
                float d = float.MaxValue;
                for (int i = 0; i < near.Length; i++)
                    d = math.min(d, math.min(near[i].Distance(q), banks[i].Field(q, own)));
                return d;
            };
        }

        /// <summary>Does <paramref name="shape"/> connect to the station as the riders do? A base takes a downhill end within
        /// BottomReachM, or (<paramref name="noNearerBase"/>) a run-out. A top takes a trail passing within GlideMaxM with MinRunM left
        /// below, not above its unload. A cat track takes either end beside a station (TrailEndRules.Held).
        /// <paramref name="arcM"/> = the joining arc on the shape, <paramref name="distM"/> its plan distance.</summary>
        public static bool Links(in StationGround st, TrailShape shape, byte kind, int bottomEnd, float bottomY, bool noNearerBase,
                                 System.Func<float2, float> heightAt, out float arcM, out float distM)
        {
            arcM = 0f;
            distM = float.MaxValue;
            if (shape == null || shape.Count < 2)
                return false;
            float[] arc = TrailRules.Arc(shape.Pos);
            float len = arc[arc.Length - 1];
            float2 bottom = shape.Pos[bottomEnd == 1 ? shape.Count - 1 : 0];
            if (kind == TrailRules.TrailCatTrack)
            {
                for (int end = 0; end < 2; end++)
                {
                    int i = end == 1 ? shape.Count - 1 : 0;
                    float d = math.distance(shape.Pos[i], st.Origin);
                    if (d <= TrailEndRules.StationReachM + 0.5f * shape.Width[i] + TrailEndRules.BuildingLinkM && d < distM)
                    {
                        distM = d;
                        arcM = end == 1 ? len : 0f;
                    }
                }
            }
            if (st.IsBase)
            {
                float d = math.distance(bottom, st.Origin);
                bool reaches = d <= SkiCarrierRules.BottomReachM
                               || (noNearerBase && d <= SkiCarrierRules.RunOutM && st.Y <= bottomY + SkiCarrierRules.RunOutClimbM);
                if (reaches && d < distM)
                {
                    distM = d;
                    arcM = bottomEnd == 1 ? len : 0f;
                }
            }
            else
            {
                float best = float.MaxValue, at = 0f;
                for (int i = 0; i + 1 < shape.Count; i++)
                {
                    float d = RingMath.SegDistance(st.Origin, shape.Pos[i], shape.Pos[i + 1], out float t);
                    if (d < best)
                    {
                        best = d;
                        at = math.lerp(arc[i], arc[i + 1], t);
                    }
                }
                float below = bottomEnd == 1 ? len - at : at;
                if (best <= SkiCarrierRules.GlideMaxM && below >= SkiCarrierRules.MinRunM && best < distM
                    && (heightAt == null || heightAt(TrailRules.PointAt(shape.Pos, arc, at)) <= st.Y + SkiCarrierRules.EntryAboveStationM))
                {
                    distM = best;
                    arcM = at;
                }
            }
            return distM < float.MaxValue;
        }

        /// <summary>The trail at <paramref name="arcM"/> covers the whole station by itself: no patch to lay.</summary>
        public static bool Covered(in StationGround st, TrailShape shape, float arcM, float distM) =>
            distM + st.Radius + 2f <= 0.5f * BaseApronRules.WidthAt(shape, TrailRules.Arc(shape.Pos), arcM);

        /// <summary>The patch from the trail's spine at <paramref name="arcM"/> to the station: straight, from under the trail, flaring to
        /// WrapM around the station's ground. <paramref name="stopAt"/>: end there instead (an obstacle).</summary>
        public static TrailShape Patch(TrailShape trail, float arcM, in StationGround st, float2? stopAt = null)
        {
            float[] arc = TrailRules.Arc(trail.Pos);
            float2 from = TrailRules.PointAt(trail.Pos, arc, arcM);
            float2 to = st.Origin - from;
            float d = math.length(to);
            float2 dir = d > 1e-3f ? to / d : st.AxisZ;
            float2 start = from - dir * PatchUnderM, target = stopAt ?? st.Origin + dir * BaseApronRules.TipPastM;
            float wide = 2f * (st.Radius + BaseApronRules.WrapM);
            float w0 = math.clamp(BaseApronRules.WidthAt(trail, arc, arcM) - 2f * BaseApronRules.UnderInsetM, BaseApronRules.MinWidthM, wide);
            float chord = math.distance(start, target);
            int n = math.max(2, (int)math.ceil(chord / BaseApronRules.StepM));
            var s = new TrailShape(n + 1);
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                float f = math.saturate((t - (1f - BaseApronRules.FlareShare)) / BaseApronRules.FlareShare);
                s.Pos[i] = math.lerp(start, target, t);
                s.Width[i] = math.lerp(w0, wide, f * f * (3f - 2f * f));
            }
            return s;
        }

        /// <summary>Patch, cut before the first obstacle on its way (ApronClip). Null when nothing is left past the trail.</summary>
        public static TrailShape PlanPatch(TrailShape trail, float arcM, in StationGround st, ApronClip clip, out bool cut)
        {
            cut = false;
            TrailShape s = Patch(trail, arcM, st);
            float at = BaseApronRules.CutAt(s, PatchUnderM, clip);
            if (at < 0f)
                return s;
            cut = true;
            if (at - PatchUnderM < BaseApronRules.MinRunM)
                return null;
            return Patch(trail, arcM, st, TrailRules.PointAt(s.Pos, TrailRules.Arc(s.Pos), at));
        }

        /// <summary>No step along the patch's way is steeper than PatchMaxGrade. <paramref name="heights"/> at the patch's points.</summary>
        public static bool GentleEnough(TrailShape patch, float[] heights)
        {
            for (int i = 1; i < patch.Count; i++)
                if (math.abs(heights[i] - heights[i - 1]) > PatchMaxGrade * math.distance(patch.Pos[i], patch.Pos[i - 1]) + 0.01f)
                    return false;
            return true;
        }
    }
}
