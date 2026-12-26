// The rows of the tower search (LiftTowerPlanner.Search.cs): which towers a span from one source (sample, member) can end at. A plan of a long
// line runs the search many times (the station rule, the tower cap, one plan per side of a crossing), and all of them ask the same spans. So
// a row is made once per line, from one scan along the ground (SpanScan) instead of a walk over every span.
// The scan never decides a close call: there the exact judge does (SpanClear). So a row holds what that judge says for every span.
// The buffers belong to the thread, because the lift tool makes a new planner for every plan.
// Work is counted (LiftTowerPlan.SearchWork), so LiftBatch PlanCostTests holds the cost without a clock.
// Engine notes: EngineNotes/LiftTowerPlanner.md, "What a plan costs".

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftTowerPlanner
    {
        /// <summary>What the spans from one source ask of their far rope, for far ends that only move away. Each ground sample is a line in the span
        /// length d: the least far rope is ri + 4 h d + (need - ri) d / x - 4 h x, with x from the source and h the sag ratio. The highest of
        /// those lines rules the floor, the lowest the cap, and each rule changes hands in one direction only. So the scan keeps two short
        /// lists. The exact bound lies between LoMin and Lo, and between Hi and HiMax: a rope over Lo and under Hi is clear, one under LoMin or over
        /// HiMax is not.</summary>
        private sealed class SpanScan
        {
            private const double Err = 1e-3;   // float rounding of the exact judge's last sum, m. The lines carry that of its quotient (LE, HE)
            private double[] m_LA = new double[0], m_LX = new double[0], m_LE = new double[0], m_HA = new double[0], m_HX = new double[0], m_HE = new double[0];
            private int m_LHead, m_LTail, m_HTail;
            private double m_Ri, m_Sag, m_MaxA, m_MaxE;
            private bool m_Capped;

            public double LoMin, Lo, Hi, HiMax;

            public void Start(int samples, double ri, double sagRatio, bool capped)
            {
                if (m_LA.Length < samples)
                {
                    m_LA = new double[samples]; m_LX = new double[samples]; m_LE = new double[samples];
                    m_HA = new double[samples]; m_HX = new double[samples]; m_HE = new double[samples];
                }
                m_LHead = m_LTail = m_HTail = 0;
                m_MaxA = double.NegativeInfinity;
                m_Ri = ri;
                m_Sag = 4.0 * sagRatio;
                m_Capped = capped;
            }

            /// <summary>The next ground sample, <paramref name="x"/> meters past the source: the rope stays over <paramref name="need"/> and under
            /// <paramref name="cap"/> there.</summary>
            public void Push(double x, double need, double cap)
            {
                double inv = 1.0 / x, num = need - m_Ri, err = 2e-3 + math.abs(num) * 5e-4 * inv, a = (num + err) * inv;
                if (a > m_MaxA)
                {
                    m_MaxA = a;
                    m_MaxE = err * inv;
                    // A new line starts lower than all before it, so only a steeper one ever rules. It retires the ones it overtakes first.
                    while (m_LTail - m_LHead >= 2 &&
                           (x - m_LX[m_LTail - 2]) * (m_LA[m_LTail - 1] - m_LA[m_LTail - 2]) <= (m_LX[m_LTail - 1] - m_LX[m_LTail - 2]) * (a - m_LA[m_LTail - 2]))
                        m_LTail--;
                    m_LA[m_LTail] = a; m_LX[m_LTail] = x; m_LE[m_LTail++] = err * inv;
                }
                if (!m_Capped)
                    return;
                num = cap - m_Ri;
                err = 2e-3 + math.abs(num) * 5e-4 * inv;
                a = (num - err) * inv;
                while (m_HTail > 0 && m_HA[m_HTail - 1] >= a)
                    m_HTail--;
                while (m_HTail >= 2 &&
                       (x - m_HX[m_HTail - 2]) * (a - m_HA[m_HTail - 1]) <= (x - m_HX[m_HTail - 1]) * (a - m_HA[m_HTail - 2]))
                    m_HTail--;
                m_HA[m_HTail] = a; m_HX[m_HTail] = x; m_HE[m_HTail++] = err * inv;
            }

            /// <summary>The bounds at a far end <paramref name="d"/> meters from the source. <paramref name="floorSag"/> false: the floor counts no sag
            /// (FloorSag).</summary>
            public void Query(double d, bool floorSag)
            {
                double at = m_Ri + m_Sag * d;
                LoMin = Lo = double.NegativeInfinity;
                Hi = HiMax = double.PositiveInfinity;
                if (!floorSag)
                {
                    if (m_LTail > 0)
                    {
                        Lo = m_Ri + d * m_MaxA + Err;
                        LoMin = Lo - 2.0 * (Err + d * m_MaxE);
                    }
                }
                else if (m_LTail > m_LHead)
                {
                    while (m_LTail - m_LHead >= 2 && m_LA[m_LHead + 1] * d - m_Sag * m_LX[m_LHead + 1] >= m_LA[m_LHead] * d - m_Sag * m_LX[m_LHead])
                        m_LHead++;
                    Lo = at + m_LA[m_LHead] * d - m_Sag * m_LX[m_LHead] + Err;
                    LoMin = Lo - 2.0 * (Err + d * m_LE[m_LHead]);
                }
                if (m_HTail > 0)
                {
                    while (m_HTail >= 2 && m_HA[m_HTail - 2] * d - m_Sag * m_HX[m_HTail - 2] <= m_HA[m_HTail - 1] * d - m_Sag * m_HX[m_HTail - 1])
                        m_HTail--;
                    Hi = at + m_HA[m_HTail - 1] * d - m_Sag * m_HX[m_HTail - 1] - Err;
                    HiMax = Hi + 2.0 * (Err + d * m_HE[m_HTail - 1]);
                }
            }

            /// <summary>After Query(d, true): no longer span from this source is clear either. The two ruling samples ask for more than they leave,
            /// and by more with every meter.</summary>
            public bool Closed(double d)
            {
                if (m_LTail <= m_LHead || m_HTail == 0)
                    return false;
                double gap = m_LA[m_LHead] - 2.0 * m_LE[m_LHead] - m_HA[m_HTail - 1] - 2.0 * m_HE[m_HTail - 1];
                return gap > 0.0 && d * gap - m_Sag * (m_LX[m_LHead] - m_HX[m_HTail - 1]) > Tol + 4.0 * Err;
            }
        }

        /// <summary>The rows of one kind (strict or soft). Row r = sample * ladder + member (the line's first end: its slot 0). Its entries At[r]
        /// to End[r] ascend by far sample: To = far sample * 256 + a bit per far member.</summary>
        private sealed class RowTable
        {
            public int[] At = new int[0], End = new int[0];
            public int[] To = new int[1024];
            public byte[] Cross = new byte[1024];   // strict: 0 = not asked yet, else 1 + 2 * the members that also pass the crossings
            public int[] ViolAt = new int[1024];    // soft: the entry's first shortfall in Viol, one per set bit
            public float[] Viol = new float[1024];
            public int Count, Viols;

            public void Reset(int rows)
            {
                if (At.Length < rows)
                {
                    At = new int[rows];
                    End = new int[rows];
                }
                for (int r = 0; r < rows; r++)
                    At[r] = -1;
                Count = Viols = 0;
            }

            public void Add(int to, int violAt = 0)
            {
                if (Count == To.Length)
                {
                    Array.Resize(ref To, 2 * Count);
                    Array.Resize(ref Cross, 2 * Count);
                    Array.Resize(ref ViolAt, 2 * Count);
                }
                Cross[Count] = 0;
                ViolAt[Count] = violAt;
                To[Count++] = to;
            }

            public void AddViol(float v)
            {
                if (Viols == Viol.Length)
                    Array.Resize(ref Viol, 2 * Viols);
                Viol[Viols++] = v;
            }
        }

        private sealed class SearchBuffers
        {
            public readonly SpanScan Scan = new SpanScan();
            public readonly RowTable Strict = new RowTable(), Soft = new RowTable();
            public double[] Need = new double[0], Cap = new double[0];     // per sample: the least and the highest rope
            public byte[] Stands = new byte[0], StandsSoft = new byte[0];  // per sample: the members a tower there may have
            public float[] XNext = new float[0];                           // per sample: the next crossing after it (+inf: none)
            public float[] Up = new float[0], Rise = new float[0];         // per member: its rope over the ground, its node over the shortest one's
            public int[] Steps = new int[0];                               // per member: LiftTowerPlanConstants.MemberSteps
            public bool[] Blocked = new bool[0];                           // per sample: no tower there in this search
            public int[] Left = new int[0];                                // per state: the fewest towers from there to the segment's end
            public byte[] EndAsked = new byte[0];                          // per state: 0 not asked, 1 the span to the segment's end fails, 2 it is fine
            public float[] EndViol = new float[0];
            public MinCost[] MinCost = new MinCost[0];
            public Cost[] Cost = new Cost[0];
            public bool[] Reached = new bool[0];
        }

        [ThreadStatic] private static SearchBuffers s_Buffers;
        private SearchBuffers m_B;
        private bool m_RowsReady;       // the strict rows are this line's (the plans of one Plan call share them)
        private long m_SearchWork;

        /// <summary>Test hook: the search without its shortcuts (every state, every shortfall, every side of every crossing). It also compares each strict
        /// row with the exact judge, span by span, and TowersLeft with a search for the fewest towers: Faults counts the differences.</summary>
        internal bool Exhaustive { get; set; }
        internal int Faults { get; private set; }

        /// <summary>A new line: nothing of the last one counts.</summary>
        private void ResetSearch()
        {
            m_B = s_Buffers ?? (s_Buffers = new SearchBuffers());
            m_RowsReady = false;
            m_SearchWork = 0;
        }

        /// <summary>After Sample and PrepareCrossings. The strict rows stay for the next plan of the same line: only what the crossings say about
        /// them is new.</summary>
        private void PrepareSearch()
        {
            SearchBuffers b = m_B;
            int count = m_N + 1, L = m_C.Ladder.Length;
            if (!m_RowsReady)
            {
                if (b.Need.Length < count)
                {
                    b.Need = new double[count]; b.Cap = new double[count]; b.Stands = new byte[count]; b.StandsSoft = new byte[count];
                    b.XNext = new float[count]; b.Blocked = new bool[count];
                }
                bool capped = m_C.MaxRopeAboveGroundM > 0f;
                for (int k = 0; k < count; k++)
                {
                    b.Need[k] = (double)m_C.CarrierDropM + m_Floor[k] + m_High[k];
                    b.Cap[k] = (double)m_Cap[k] + m_Centre[k];
                    int strict = 0, soft = 0;
                    for (int m = 0; m < L; m++)
                    {
                        if (!MemberAllowed(k, m))
                            continue;
                        if (NodeOk(k, m))
                            strict |= 1 << m;
                        if (!(capped && Rope(k, m) - m_Centre[k] > m_Cap[k] + Tol))
                            soft |= 1 << m;
                    }
                    b.Stands[k] = (byte)strict;
                    b.StandsSoft[k] = (byte)soft;
                }
                Room(ref b.Up, L);
                Room(ref b.Rise, L);
                Room(ref b.Steps, L);
                for (int m = 0; m < L; m++)
                {
                    b.Up[m] = m_C.RopeAboveBase(m);
                    b.Rise[m] = LiftTowerEdit.ElevationM(m_C, m);
                    b.Steps[m] = m_C.MemberSteps(m);
                }
                b.Strict.Reset(count * L);
                m_RowsReady = true;
            }
            else
            {
                Array.Clear(b.Strict.Cross, 0, b.Strict.Count);
            }
            for (int k = 0; k < count; k++)
            {
                float next = float.PositiveInfinity;
                for (int x = 0; x < m_XN; x++)
                    if (m_XS[x] > m_S[k])
                        next = math.min(next, m_XS[x]);
                b.XNext[k] = next;
            }
            m_SoftU = SoftProbe;
        }

        private static T[] Room<T>(ref T[] a, int n)
        {
            if (a.Length < n)
                a = new T[math.max(n, a.Length + a.Length / 2)];
            return a;
        }

        /// <summary>The members of <paramref name="mask"/> at tower <paramref name="k2"/> that keep the span from (k, rk) clear: the floor and the cap
        /// at every inner sample, no crossing. The scan holds the samples between them.</summary>
        private int ClearMask(SpanScan z, int k, float rk, int k2, int mask)
        {
            float d = SpanS(k2) - SpanS(k);
            z.Query(d, m_UseSag || InfillTowers(m_S[k2] - m_S[k]) == 0);
            if (z.LoMin > z.HiMax + Tol)
                return 0;
            if (z.Lo > z.Hi + Tol)
                return ExactMask(k, rk, k2, mask, false);
            float[] up = m_B.Up;
            double ground = m_Centre[k2], lo = z.Lo - Tol, loMin = z.LoMin - Tol, hi = z.Hi + Tol, hiMax = z.HiMax + Tol;
            int clear = 0;
            for (int m2 = 0, left = mask; left != 0; m2++, left >>= 1)
            {
                if ((left & 1) == 0)
                    continue;
                double r2 = ground + up[m2];
                if (r2 < loMin)
                    continue;
                if (r2 > hiMax)
                    break;   // ropes ascend with the ladder
                if (r2 < lo || r2 > hi)
                    return ExactMask(k, rk, k2, mask, false);
                clear |= 1 << m2;
            }
            return clear;
        }

        /// <summary>ClearMask by the exact judge. With <paramref name="crossings"/> also the crossings' box clearance.</summary>
        private int ExactMask(int k, float rk, int k2, int mask, bool crossings)
        {
            float lo, hi;
            if (!(crossings ? SpanInterval(k, rk, k2, out lo, out hi) : SpanClear(k, rk, k2, out lo, out hi)))
                return 0;
            int clear = 0;
            for (int m2 = 0; mask != 0; m2++, mask >>= 1)
            {
                if ((mask & 1) == 0)
                    continue;
                float r2 = Rope(k2, m2);
                if (!(r2 < lo - Tol) && !(r2 > hi + Tol))
                    clear |= 1 << m2;
            }
            return clear;
        }

        /// <summary>The members of <paramref name="mask"/>, each clear without the crossings, that are clear with them too.</summary>
        private int CrossMask(int k, float rk, int k2, int mask)
        {
            const float Sure = 1e-3f;
            m_SearchWork++;
            float lo = float.NegativeInfinity, hi = float.PositiveInfinity;
            if (!CrossBounds(k, rk, k2, ref lo, ref hi))
                return 0;
            int pass = 0;
            for (int m2 = 0, left = mask; left != 0; m2++, left >>= 1)
            {
                if ((left & 1) == 0)
                    continue;
                float r2 = Rope(k2, m2);
                if (r2 < lo - Tol || r2 > hi + Tol)
                    continue;
                if (r2 < lo + Sure || r2 > hi - Sure)
                    return ExactMask(k, rk, k2, mask, true);
                pass |= 1 << m2;
            }
            return pass;
        }

        /// <summary>The far members of strict entry <paramref name="e"/> that pass the crossings too (asked once per plan).</summary>
        private int Crossed(RowTable t, int e, int k, float rk, int k2, int mask)
        {
            int known = t.Cross[e];
            if (known == 0)
                t.Cross[e] = (byte)(known = 1 | (CrossMask(k, rk, k2, mask) << 1));
            return known >> 1;
        }

        /// <summary>The members at <paramref name="k2"/> whose edge from (k, mk) passes the engine's slope rule (SlopeOk).</summary>
        private int SlopeMask(int k, int mk, int k2, int mask)
        {
            if (!CheckEdgeSlope || !(m_C.MaxEdgeSlope > 0f))
                return mask;
            // SlopeExcess, with the parts that all members share taken out.
            float[] rise = m_B.Rise;
            float ya = NodeY(k, mk), ground = m_Centre[k2], most = EdgeSlopeKeep * m_C.MaxEdgeSlope * math.abs(m_S[k2] - m_S[k]);
            if (!math.isfinite(ya))
                return mask;
            int pass = 0;
            for (int m2 = 0; mask != 0; m2++, mask >>= 1)
                if ((mask & 1) != 0 && math.abs(ground + rise[m2] - ya) - most <= 0f)
                    pass |= 1 << m2;
            return pass;
        }

        /// <summary>The strict row of source (k, mk), made when it is first asked for. It knows no pins, removed spots, roads, crossings or station
        /// clearance: the search asks for those.</summary>
        private int StrictRow(int k, int mk)
        {
            SearchBuffers b = m_B;
            RowTable t = b.Strict;
            int row = k * m_C.Ladder.Length + math.max(mk, 0);
            if (t.At[row] >= 0)
                return row;
            t.At[row] = t.Count;
            float rk = Rope(k, mk), maxSpan = m_C.MaxSpanM + 1e-3f, sa = SpanS(k);
            SpanScan z = b.Scan;
            z.Start(m_N + 1, rk, m_C.SagRatio, m_C.MaxRopeAboveGroundM > 0f);
            bool closed = false;
            for (int k2 = k + 1; k2 < m_N && m_S[k2] - m_S[k] <= maxSpan; k2++)
            {
                if (closed)
                {
                    if (ExactMask(k, rk, k2, b.Stands[k2], false) != 0)
                        Faults++;
                    continue;
                }
                if (k2 - 1 > k)
                    z.Push(m_S[k2 - 1] - sa, b.Need[k2 - 1], b.Cap[k2 - 1]);
                m_SearchWork++;
                int mask = b.Stands[k2];
                if (mask != 0)
                    mask = ClearMask(z, k, rk, k2, mask);
                else
                    z.Query(SpanS(k2) - sa, true);
                if (Exhaustive && mask != ExactMask(k, rk, k2, b.Stands[k2], false))
                    Faults++;
                if (mask != 0)
                    mask = SlopeMask(k, mk, k2, mask);
                if (mask != 0)
                    t.Add((k2 << 8) | mask);
                else if (z.Closed(SpanS(k2) - sa))
                {
                    if (!Exhaustive)
                        break;
                    closed = true;
                }
            }
            t.End[row] = t.Count;
            return row;
        }

        /// <summary>The soft rows take a tower only up to this shortfall (m). A line's least shortfall is mostly small, and a span far under the
        /// ground costs the most to judge. SearchSoft raises it until the best way lies well inside. SoftProbe = shortfalls not counted (is
        /// there any way at all?). SoftResort = the last resort's only limit without pins: a line that is short by more is not built.</summary>
        private float m_SoftU;
        private const float SoftProbe = -1f, SoftResort = 0.1f, SoftFirst = 0.5f, SoftRaise = 6f, SoftLast = 100f;

        /// <summary>The soft row of source (k, mk): the cap, the slope rule, the station clearance and the crossings are hard, a floor shortfall
        /// (with the tower's own) is written down.</summary>
        private int SoftRow(int k, int mk)
        {
            SearchBuffers b = m_B;
            RowTable t = b.Soft;
            int row = k * m_C.Ladder.Length + math.max(mk, 0);
            if (t.At[row] >= 0)
                return row;
            t.At[row] = t.Count;
            bool probe = m_SoftU < 0f;
            float rk = Rope(k, mk), maxSpan = m_C.MaxSpanM + 1e-3f, sa = SpanS(k);
            SpanScan z = b.Scan;
            z.Start(m_N + 1, rk, m_C.SagRatio, m_C.MaxRopeAboveGroundM > 0f);
            for (int k2 = k + 1; k2 < m_N && m_S[k2] - m_S[k] <= maxSpan; k2++)
            {
                if (k2 - 1 > k)
                    z.Push(m_S[k2 - 1] - sa, b.Need[k2 - 1], b.Cap[k2 - 1]);
                m_SearchWork++;
                int mask = b.StandsSoft[k2];
                if (mask == 0 || NearStation(k2))
                    continue;
                z.Query(SpanS(k2) - sa, true);
                bool crossed = b.XNext[k] < m_S[k2], asked = false;
                float lo = float.NegativeInfinity, hi = float.PositiveInfinity;   // the exact bounds, once asked
                int pass = 0, violAt = t.Viols;
                for (int m2 = 0; mask != 0; m2++, mask >>= 1)
                {
                    if ((mask & 1) == 0)
                        continue;
                    float r2 = Rope(k2, m2), viol = 0f;
                    if (r2 > z.Hi + Tol)
                    {
                        if (r2 > z.HiMax + Tol)
                            break;   // ropes ascend with the ladder
                        if (!asked)
                            SpanBounds(k, rk, k2, out lo, out hi);
                        asked = true;
                        if (r2 > hi + Tol)
                            break;
                    }
                    if (SlopeMask(k, mk, k2, 1 << m2) == 0 || (crossed && CrossShort(k, rk, k2, r2, out _, out _) > Tol))
                        continue;
                    if (!probe)
                    {
                        if (r2 < z.Lo - Tol)
                        {
                            bool below = r2 < z.LoMin - Tol;
                            if (!below)
                            {
                                if (!asked)
                                    SpanBounds(k, rk, k2, out lo, out hi);
                                asked = true;
                                below = r2 < lo - Tol;
                            }
                            if (below)
                                viol = FloorShortfall(k, rk, k2, r2, m_SoftU);
                        }
                        viol += NodeShortfall(k2, m2);
                        if (viol > m_SoftU)
                            continue;
                    }
                    pass |= 1 << m2;
                    t.AddViol(viol);
                }
                if (pass != 0)
                    t.Add((k2 << 8) | pass, violAt);
            }
            t.End[row] = t.Count;
            return row;
        }
    }
}
