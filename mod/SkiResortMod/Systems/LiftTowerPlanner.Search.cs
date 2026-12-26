// The tower search of LiftTowerPlanner (phases a + b): a shortest path over samples x ladder members, on the rows of
// LiftTowerPlanner.Rows.cs. MinTowers, ChooseSeedMembers and FallbackSegment (LiftTowerPlanner.cs) call it.
// The search with a tower cap keeps the tower count in its state. TowersLeft says from the end how many towers each state still needs, so that
// search enters only states that can arrive within the cap: two or three counts per state, not all of them.
// Engine notes: EngineNotes/LiftTowerPlanner.md, "What a plan costs".

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftTowerPlanner
    {
        /// <summary>MinTowers' search over samples x ladder members from working node a to b: the best end state under
        /// MinCost.Better(worth). A value cap >= 0 adds the tower count to the state (layer t = towers so far, at most cap). The result is
        /// exact for the best arrangement with at most cap towers, which the plain search is not (it keeps one state per sample and
        /// member). The search must visit the working nodes between a and b (ChooseSeedMembers), at any member. m_MinCost / m_Reached hold
        /// the search the walk back reads (state index t * (m_N + 1) * L + k * L + m).
        /// With a cap, the plain search of the same segment ran just before and TowersLeft read it. A state that cannot reach the end within the
        /// cap is not entered. It could not have fed one that can, so the best way is the same.</summary>
        private bool SearchMin(int a, int b, float worth, int cap, out MinCost end) =>
            m_Soft ? SearchSoft(a, b, worth, cap, out end) : SearchMin<StrictSearch>(a, b, worth, cap, out end);

        /// <summary>The soft search, with the shortfall limit raised until the best way lies inside it. A way over the limit is worse than the best
        /// one, so leaving it out changes nothing.</summary>
        private bool SearchSoft(int a, int b, float worth, int cap, out MinCost end)
        {
            for (;;)
            {
                bool probe = m_SoftU < 0f;
                if (probe)
                    m_B.Soft.Reset((m_N + 1) * m_C.Ladder.Length);
                bool found = SearchMin<SoftSearch>(a, b, worth, -1, out end);
                if (found && cap >= 0 && !probe)
                {
                    TowersLeft<SoftSearch>(a, b);
                    found = SearchMin<SoftSearch>(a, b, worth, cap, out end);
                }
                if (probe ? !found : float.IsPositiveInfinity(m_SoftU) || (found && end.Viol <= m_SoftU - 0.01f))
                    return found;
                bool only = m_LastResort && m_Unpinned;
                if (only && !probe)
                {
                    m_Stopped = true;
                    return false;
                }
                m_SoftU = Exhaustive ? float.PositiveInfinity : only ? SoftResort : probe ? SoftFirst : m_SoftU >= SoftLast ? float.PositiveInfinity : m_SoftU * SoftRaise;
                m_B.Soft.Reset((m_N + 1) * m_C.Ladder.Length);
            }
        }

        /// <summary>A search over the samples i to j begins: where no tower may stand, and nothing known yet about the spans to its end.</summary>
        private void OpenSegment(int i, int j)
        {
            SearchBuffers b = m_B;
            int L = m_C.Ladder.Length, minGap = MinGap(), states = (m_N + 1) * L;
            for (int k = i; k <= j; k++)
                b.Blocked[k] = k > j - minGap || TooNear(k, j) || IsForbidden(k) || NearStation(k);
            Room(ref b.EndAsked, states);
            Room(ref b.EndViol, states);
            Array.Clear(b.EndAsked, i * L, (j - i + 1) * L);
            MarkCrests(i, j);
        }

        /// <summary>The span from (k, mk) to the segment's end node (j, mj) is allowed. Soft: its floor shortfall is
        /// <paramref name="viol"/>.</summary>
        private bool Arrives(bool soft, int k, int mk, int j, int mj, out float viol)
        {
            SearchBuffers b = m_B;
            int state = k * m_C.Ladder.Length + math.max(mk, 0);
            if (b.EndAsked[state] == 0)
            {
                float rk = Rope(k, mk), rj = Rope(j, mj), v = 0f;
                bool ok = SlopeOk(k, mk, j, mj) &&
                          (soft ? SoftArrive(k, rk, j, rj, out v) : SpanInterval(k, rk, j, out float lo, out float hi) && rj >= lo - Tol && rj <= hi + Tol);
                b.EndAsked[state] = (byte)(ok ? 2 : 1);
                b.EndViol[state] = v;
            }
            viol = b.EndViol[state];
            return b.EndAsked[state] == 2;
        }

        /// <summary>SearchMin for one mode, a struct type argument so the JIT compiles the strict search without the soft branches.</summary>
        private bool SearchMin<TMode>(int a, int b, float worth, int cap, out MinCost end) where TMode : struct, ISearchMode
        {
            bool soft = default(TMode).Soft;
            SearchBuffers buf = m_B;
            RowTable rows = soft ? buf.Soft : buf.Strict;
            int i = m_K[a], j = m_K[b], mj = m_M[b];
            float maxSpan = m_C.MaxSpanM + 1e-3f;
            int L = m_C.Ladder.Length;
            int layers = cap >= 0 ? cap + 1 : 1, perLayer = (m_N + 1) * L;
            int states = layers * perLayer;
            MinCost[] costs = m_MinCost = Room(ref buf.MinCost, states);
            bool[] reached = m_Reached = Room(ref buf.Reached, states);
            for (int t = 0; t < layers; t++)
                Array.Clear(reached, t * perLayer + i * L, (j + 1 - i) * L);
            int minGap = MinGap();
            if (cap < 0)
                OpenSegment(i, j);
            bool[] blocked = buf.Blocked, uphill = m_UphillOfCrest;
            int[] towersLeft = buf.Left, steps = buf.Steps;
            bool prune = cap >= 0 && !Exhaustive;
            bool endReached = false, startsAtStation = StationEnd(a), endsAtStation = StationEnd(b);
            float maxViol = m_SoftU < 0f ? float.PositiveInfinity : m_SoftU;
            end = default;
            long work = 0;
            for (int t = 0; t < layers; t++)
            for (int k = i, next = a + 1; k < j; k++)
            {
                if (WorkedOut)
                {
                    m_Stopped = true;
                    return false;
                }
                while (m_K[next] <= k)
                    next++;
                int stop = m_K[next];                  // no span passes the next working node
                bool atNode = m_K[next - 1] == k;      // k is a working node: its span to the next one may be short (as MinTowers' one span)
                for (int m = 0; m < L; m++)
                {
                    MinCost from;
                    int mk = m;
                    if (k == i)
                    {
                        if (m > 0 || t > 0)
                            break;
                        from = new MinCost { Parent = -1 };
                        mk = m_M[a];
                    }
                    else
                    {
                        int st = t * perLayer + k * L + m;
                        if (!reached[st])
                            continue;
                        from = costs[st];
                        from.Parent = st;
                    }
                    // To the segment's end node.
                    float dEnd = m_S[j] - m_S[k];
                    if (k > i && stop == j && (atNode || (j - k >= minGap && !TooNear(k, j))) && dEnd <= maxSpan && Arrives(soft, k, mk, j, mj, out float endViol))
                    {
                        MinCost c = from;
                        c.Viol += endViol;
                        c.SumSq += dEnd * dEnd;
                        if (endsAtStation)
                            c.EndRiseM += EndCost(m, dEnd);
                        if (!endReached || c.Better(end, worth))
                        {
                            end = c;
                            endReached = true;
                        }
                    }
                    // To a tower (k2, m2).
                    if (cap >= 0 && from.Towers >= cap)
                        continue;
                    int row = soft ? SoftRow(k, mk) : StrictRow(k, mk);
                    int[] to = rows.To;
                    float rk = Rope(k, mk), crossing = soft ? float.PositiveInfinity : buf.XNext[k];   // a soft row knows the crossings
                    int towers = from.Towers + 1, layer = cap >= 0 ? towers * perLayer : 0;
                    bool first = k == i && startsAtStation;
                    for (int e = rows.At[row], last = rows.End[row]; e < last; e++)
                    {
                        int k2 = to[e] >> 8, mask = to[e] & 0xFF;
                        if (k2 > stop)
                            break;
                        if (k2 == stop && stop < j)
                        {
                            if (!atNode && (k2 - k < minGap || TooNear(k, k2)))
                                continue;
                        }
                        else if (k2 - k < minGap || blocked[k2] || TooNear(k, k2))
                            continue;
                        if (m_S[k2] > crossing)
                            mask = Crossed(rows, e, k, rk, k2, mask);
                        float d = m_S[k2] - m_S[k], sumSq = from.SumSq + d * d;
                        int breaks = from.Breaks + (uphill[k2] ? 1 : 0), violAt = rows.ViolAt[e];
                        for (int m2 = 0; mask != 0; m2++, mask >>= 1)
                        {
                            if ((mask & 1) == 0)
                                continue;
                            work++;
                            float viol = soft ? from.Viol + rows.Viol[violAt++] : 0f;
                            if (soft && viol > maxViol)
                                continue;
                            int at = k2 * L + m2;
                            if (prune && towers + towersLeft[at] > cap)
                                continue;
                            at += layer;
                            float rise = first ? from.EndRiseM + EndCost(m2, d) : from.EndRiseM;
                            int members = from.Members + steps[m2];
                            if (reached[at] && !Beats(ref costs[at], viol, towers, rise, breaks, members, sumSq, worth))
                                continue;
                            costs[at] = new MinCost
                            {
                                Viol = viol, Towers = towers, EndRiseM = rise, Breaks = breaks, Members = members, SumSq = sumSq, Parent = from.Parent,
                            };
                            reached[at] = true;
                        }
                    }
                }
            }
            m_SearchWork += work;
            return endReached;
        }

        /// <summary>MinCost.Better without a copy: an arrival with these numbers beats the state <paramref name="o"/>.</summary>
        private static bool Beats(ref MinCost o, float viol, int towers, float rise, int breaks, int members, float sumSq, float towerWorthM)
        {
            if (viol != o.Viol && math.abs(viol - o.Viol) > 1e-3f) return viol < o.Viol;
            if (towerWorthM > 0f)
            {
                float x = towers * towerWorthM + rise, y = o.Towers * towerWorthM + o.EndRiseM;
                if (math.abs(x - y) > 1e-3f) return x < y;
            }
            if (towers != o.Towers) return towers < o.Towers;
            if (math.abs(rise - o.EndRiseM) > 1e-3f) return rise < o.EndRiseM;
            if (breaks != o.Breaks) return breaks > o.Breaks;
            if (members != o.Members) return members < o.Members;
            return sumSq < o.SumSq - 1e-3f;
        }

        private const int NoWay = 1 << 20;   // SearchBuffers.Left: no way to the end

        /// <summary>The fewest towers from working node a to b, and from every state the plain search just reached to b (SearchBuffers.Left). It
        /// walks the same rows from the end. A row is left as soon as no far sample in reach can do better.</summary>
        private int TowersLeft<TMode>(int a, int b) where TMode : struct, ISearchMode
        {
            bool soft = default(TMode).Soft;
            SearchBuffers buf = m_B;
            RowTable rows = soft ? buf.Soft : buf.Strict;
            int i = m_K[a], j = m_K[b], mj = m_M[b], L = m_C.Ladder.Length, minGap = MinGap();
            float maxSpan = m_C.MaxSpanM + 1e-3f;
            int[] left = Room(ref buf.Left, (m_N + 1) * L);
            for (int q = i * L; q < (j + 1) * L; q++)
                left[q] = NoWay;
            long work = 0;
            for (int k = j - 1, next = b; k >= i; k--)
            {
                while (m_K[next - 1] > k)
                    next--;
                int stop = m_K[next];
                bool atNode = m_K[next - 1] == k;
                int best = NoWay;   // no state at k needs fewer than this
                for (int k2 = k + 1; k2 <= stop && k2 < j && m_S[k2] - m_S[k] <= maxSpan; k2++)
                    for (int m2 = 0; m2 < L; m2++)
                        best = math.min(best, left[k2 * L + m2] + 1);
                for (int m = 0; m < L; m++)
                {
                    int mk = k == i ? m_M[a] : m, at = k * L + math.max(mk, 0);
                    if (k == i ? m > 0 : !m_Reached[at])
                        continue;
                    if (k > i && stop == j && (atNode || (j - k >= minGap && !TooNear(k, j))) && m_S[j] - m_S[k] <= maxSpan && Arrives(soft, k, mk, j, mj, out _))
                    {
                        left[at] = 0;
                        continue;
                    }
                    int row = soft ? SoftRow(k, mk) : StrictRow(k, mk), fewest = NoWay;
                    float rk = Rope(k, mk), crossing = soft ? float.PositiveInfinity : buf.XNext[k];
                    for (int e = rows.End[row] - 1; e >= rows.At[row] && fewest > best; e--)
                    {
                        int k2 = rows.To[e] >> 8, mask = rows.To[e] & 0xFF;
                        if (k2 > stop)
                            continue;
                        if (k2 == stop && stop < j)
                        {
                            if (!atNode && (k2 - k < minGap || TooNear(k, k2)))
                                continue;
                        }
                        else if (k2 - k < minGap || buf.Blocked[k2] || TooNear(k, k2))
                            continue;
                        if (m_S[k2] > crossing)
                            mask = Crossed(rows, e, k, rk, k2, mask);
                        for (int m2 = 0; mask != 0; m2++, mask >>= 1)
                            if ((mask & 1) != 0)
                            {
                                work++;
                                fewest = math.min(fewest, left[k2 * L + m2] + 1);
                            }
                    }
                    left[at] = fewest;
                }
            }
            m_SearchWork += work;
            return left[i * L + math.max(m_M[a], 0)];
        }
    }
}
