// SkierClearBake: from the things that stand on a run to the sections and free gaps of SkierClear. Runs on a worker after a change, never
// per skier or per frame. Every 2 m a row across the run knows what is taken; rows close together become one section, so a skier passes a
// whole line of jumps on one side. A halfpipe is two walls beside its flat, measured from its own axis.
// Pure: Unity.Mathematics, SkierClear, SkiCarrierRules.UniformSpine, SnowcatBox. Gate: tests/TrailBatch TB-KC.
// Engine notes: EngineNotes/SkierClear.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The sections of one spine.</summary>
    internal sealed class ClearTable
    {
        public ClearSection[] Sections = Array.Empty<ClearSection>();
        public ClearGap[] Gaps = Array.Empty<ClearGap>();   // ClearSection.Gap counts from this table's first one

        /// <summary>Sections where skiers use the edge of the run; places with no way at all (left out).</summary>
        public int Narrow, Shut;

        /// <summary>Where a few skiers may stand at the side (SkiRestSpots).</summary>
        public RestSpot[] Rests = Array.Empty<RestSpot>();

        public bool Same(ClearTable o)
        {
            if (o == null || o.Sections.Length != Sections.Length || o.Gaps.Length != Gaps.Length || o.Rests.Length != Rests.Length)
                return false;
            for (int i = 0; i < Rests.Length; i++)
                if (!Rests[i].Equals(o.Rests[i]))
                    return false;
            for (int i = 0; i < Sections.Length; i++)
                if (!Sections[i].Equals(o.Sections[i]))
                    return false;
            for (int i = 0; i < Gaps.Length; i++)
                if (!Gaps[i].Equals(o.Gaps[i]))
                    return false;
            return true;
        }
    }

    /// <summary>All things of the city's runs in squares, so each run looks only at its own.</summary>
    internal sealed class ClearGrid
    {
        private const float CellM = 64f;
        private readonly List<SnowcatBox> m_Boxes;
        private readonly Dictionary<int2, List<int>> m_Cells = new Dictionary<int2, List<int>>();

        public ClearGrid(List<SnowcatBox> boxes)
        {
            m_Boxes = boxes;
            for (int i = 0; i < boxes.Count; i++)
            {
                float r = math.length(boxes[i].Half);
                int2 lo = (int2)math.floor((boxes[i].Center - r) / CellM), hi = (int2)math.floor((boxes[i].Center + r) / CellM);
                for (int x = lo.x; x <= hi.x; x++)
                    for (int y = lo.y; y <= hi.y; y++)
                    {
                        if (!m_Cells.TryGetValue(new int2(x, y), out List<int> cell))
                            m_Cells[new int2(x, y)] = cell = new List<int>();
                        cell.Add(i);
                    }
            }
        }

        public List<SnowcatBox> Near(UniformSpine spine, float beside = 4f)
        {
            var seen = new HashSet<int2>();
            var picked = new SortedSet<int>();   // in the list's order: the same things make the same sections
            for (int k = 0; k < spine.Pos.Length; k++)
            {
                float r = spine.Half[k] + beside;
                int2 lo = (int2)math.floor((spine.Pos[k] - r) / CellM), hi = (int2)math.floor((spine.Pos[k] + r) / CellM);
                for (int x = lo.x; x <= hi.x; x++)
                    for (int y = lo.y; y <= hi.y; y++)
                        if (seen.Add(new int2(x, y)) && m_Cells.TryGetValue(new int2(x, y), out List<int> cell))
                            picked.UnionWith(cell);
            }
            var near = new List<SnowcatBox>(picked.Count);
            foreach (int i in picked)
                near.Add(m_Boxes[i]);
            return near;
        }
    }

    internal sealed class SkierClearBake
    {
        /// <summary>A skier's middle keeps this far from a thing: half a body with its arms, and some air (m).</summary>
        public const float BodyM = 0.5f;

        /// <summary>A section begins and ends this far before and after its things: half a ski (m).</summary>
        private const float AlongM = 1.5f;

        /// <summary>The flat of a halfpipe ends here, beside its axis (park_features.py, half_flat).</summary>
        public const float PipeFlatM = 3f;

        /// <summary>Sections closer than this per meter that is taken are one, within these limits (m).</summary>
        private const float JoinPerM = 4f, JoinMinM = 12f, JoinMaxM = 60f;

        /// <summary>The least room of a gap for a skier's middle; at the edge of a run that has no other way; and the least way between two
        /// sections (m).</summary>
        private const float GapM = 1.2f, EdgeGapM = 0.25f, EdgeM = 0.5f, MoveM = 9f, MovePerM = 1.8f;

        /// <summary>The low ends of a halfpipe's walls: a line may still cross there (m).</summary>
        private const float PipeLowM = 12f;

        /// <summary>What stands this close to a halfpipe follows it; the lines this far beside a pipe's axis go in when there is no way
        /// beside it (m).</summary>
        private const float LeadM = 50f, FarM = 25f;

        /// <summary>Things this close after each other are passed on one side (m).</summary>
        private const float ChainM = 30f;
        private const int ChainMax = 5;

        /// <summary>This far from a halfpipe the skiers use the whole gap beside a thing; a row that is longer is parted there, so they go
        /// apart beside it (m).</summary>
        private const float SpreadM = 32f, EntryM = 2f;

        /// <summary>Things this close are one row, passed on one side, when it leaves this much room (m).</summary>
        private const float RowGapM = 14f, RowM = 1.8f;

        private const float CellM = 32f;

        private sealed class Run
        {
            public int From, To;          // rows
            public int Pipe = -1;
            public float TakenM;          // the widest row
        }

        private readonly UniformSpine m_Spine;
        private readonly List<float2>[] m_Taken;
        private readonly int[] m_PipeAt;
        private readonly List<SnowcatPipe> m_Pipes;
        private readonly List<ClearSection> m_Sections = new List<ClearSection>();
        private readonly List<ClearGap> m_Gaps = new List<ClearGap>();
        private readonly List<bool> m_IsPipe = new List<bool>();
        private int m_Narrow, m_Shut;

        public static ClearTable Of(UniformSpine spine, List<SnowcatBox> boxes, List<SnowcatPipe> pipes)
        {
            if (spine.Pos == null || spine.Pos.Length < 2 || (boxes.Count == 0 && pipes.Count == 0))
                return new ClearTable();
            var bake = new SkierClearBake(spine, pipes);
            bake.Rows(boxes);
            bake.Join();
            bake.ShortWays();
            bake.Lead();
            bake.Room();
            bake.Widen();
            return new ClearTable { Sections = bake.m_Sections.ToArray(), Gaps = bake.m_Gaps.ToArray(), Narrow = bake.m_Narrow, Shut = bake.m_Shut };
        }

        private SkierClearBake(UniformSpine spine, List<SnowcatPipe> pipes)
        {
            m_Spine = spine;
            m_Pipes = pipes;
            m_Taken = new List<float2>[spine.Pos.Length];
            m_PipeAt = new int[spine.Pos.Length];
            for (int r = 0; r < m_PipeAt.Length; r++)
                m_PipeAt[r] = -1;
        }

        private float Usable(int r) => SkiCarrierRules.UsableHalfWidth(m_Spine.Half[r]);

        // ---- the rows ---------------------------------------------------------------------------------------------------------------

        private void Rows(List<SnowcatBox> boxes)
        {
            var cells = new Dictionary<int2, List<int>>();
            float widest = 0f;
            for (int r = 0; r < m_Taken.Length; r++)
            {
                widest = math.max(widest, m_Spine.Half[r]);
                int2 c = (int2)math.floor(m_Spine.Pos[r] / CellM);
                if (!cells.TryGetValue(c, out List<int> list))
                    cells[c] = list = new List<int>();
                list.Add(r);
            }
            void Add(SnowcatBox b, int pipe)
            {
                float reach = math.length(b.Half) + BodyM + widest + 2f;
                int2 lo = (int2)math.floor((b.Center - reach) / CellM), hi = (int2)math.floor((b.Center + reach) / CellM);
                for (int x = lo.x; x <= hi.x; x++)
                    for (int y = lo.y; y <= hi.y; y++)
                        if (cells.TryGetValue(new int2(x, y), out List<int> rows))
                            foreach (int r in rows)
                                if (Crosses(b, r, out float2 taken))
                                {
                                    (m_Taken[r] ??= new List<float2>()).Add(taken);
                                    if (pipe >= 0)
                                        m_PipeAt[r] = pipe;
                                }
            }
            foreach (SnowcatBox b in boxes)
                Add(b, -1);
            for (int k = 0; k < m_Pipes.Count; k++)
            {
                SnowcatPipe p = m_Pipes[k];
                float half = 0.5f * (0.5f * p.WidthM - PipeFlatM);
                var left = new float2(-p.Axis.y, p.Axis.x);
                for (int side = -1; side <= 1; side += 2)
                    Add(new SnowcatBox { Center = p.Origin + 0.5f * p.LengthM * p.Axis + side * (PipeFlatM + half) * left, Axis = p.Axis, Half = new float2(0.5f * p.LengthM, half) }, k);
            }
        }

        /// <summary>The offsets the box takes in a row (three lines a meter apart), with the skier's body.</summary>
        private bool Crosses(in SnowcatBox b, int r, out float2 taken)
        {
            taken = new float2(float.MaxValue, float.MinValue);
            float2 t = m_Spine.Tan[r], right = new float2(t.y, -t.x), across = new float2(-b.Axis.y, b.Axis.x), half = b.Half + BodyM;
            float limit = m_Spine.Half[r];
            for (int k = -1; k <= 1; k++)
            {
                float2 p = m_Spine.Pos[r] + k * t - b.Center;
                float lo = -limit, hi = limit;
                if (Clip(math.dot(p, b.Axis), math.dot(right, b.Axis), half.x, ref lo, ref hi) && Clip(math.dot(p, across), math.dot(right, across), half.y, ref lo, ref hi) && lo < hi)
                    taken = new float2(math.min(taken.x, lo), math.max(taken.y, hi));
            }
            float u = Usable(r);
            return taken.x < taken.y && taken.y > -u && taken.x < u;
        }

        private static bool Clip(float p, float d, float half, ref float lo, ref float hi)
        {
            if (math.abs(d) < 1e-4f)
                return math.abs(p) < half;
            float a = (-half - p) / d, b = (half - p) / d;
            lo = math.max(lo, math.min(a, b));
            hi = math.min(hi, math.max(a, b));
            return lo < hi;
        }

        // ---- the sections -----------------------------------------------------------------------------------------------------------

        private void Join()
        {
            var runs = new List<Run>();
            for (int r = 0; r < m_Taken.Length; r++)
            {
                if (m_Taken[r] == null)
                    continue;
                float taken = 0f;
                foreach (float2 t in m_Taken[r])
                    taken = math.max(taken, t.y - t.x);
                Run last = runs.Count > 0 ? runs[runs.Count - 1] : null;
                if (last == null || last.To < r - 1)
                    runs.Add(last = new Run { From = r });
                last.To = r;
                last.TakenM = math.max(last.TakenM, taken);
                if (m_PipeAt[r] >= 0)
                    last.Pipe = m_PipeAt[r];
            }
            Run open = null;
            foreach (Run run in runs)
            {
                if (open != null && open.Pipe < 0 && run.Pipe < 0 &&
                    (run.From - open.To) * m_Spine.Step < math.clamp(JoinPerM * math.max(open.TakenM, run.TakenM), JoinMinM, JoinMaxM))
                {
                    var both = new Run { From = open.From, To = run.To, TakenM = math.max(open.TakenM, run.TakenM) };
                    float room = Widest(both);
                    if (room >= 0.6f * math.min(Widest(open), Widest(run)) && room >= GapM || room >= RowM && (run.From - open.To) * m_Spine.Step < RowGapM)
                    {
                        open = both;
                        continue;
                    }
                }
                if (open != null)
                    Close(open);
                open = run;
            }
            if (open != null)
                Close(open);
        }

        /// <summary>What stands within LeadM of a halfpipe is passed on the side from which the pipe is entered or left.</summary>
        private void Lead()
        {
            int head = -1;   // the first of a chain of pipes
            for (int i = 0; i < m_Sections.Count; i++)
            {
                if (!m_IsPipe[i])
                    continue;
                ClearSection pipe = m_Sections[i];
                int near = i;
                while (near > 0 && m_Sections[near].A - m_Sections[near - 1].B < LeadM && i - near < 2)
                    near--;
                int last = i - 1;
                while (last >= 0 && !m_IsPipe[last])
                    last--;
                if (head < 0 || last < near)
                    head = i;
                Follow(i, head, pipe.TrackMean);
                if (head != i)
                    SameSides(head, i);
                for (int k = i - 1; k >= 0 && !m_IsPipe[k] && m_Sections[k].Lead == 0 && m_Sections[k + 1].A - m_Sections[k].B < LeadM && i - k <= 2; k--)
                    Follow(k, head, SkierClear.TrackAt(pipe.Track, pipe.A, pipe.B, pipe.A), pipe.A - m_Sections[k].B);
                for (int k = i + 1; k < m_Sections.Count && !m_IsPipe[k] && m_Sections[k].A - m_Sections[k - 1].B < LeadM && k - i <= 2; k++)
                    Follow(k, head, SkierClear.TrackAt(pipe.Track, pipe.A, pipe.B, pipe.B), m_Sections[k].A - pipe.B);
            }
            int chain = 0;
            for (int i = 1; i < m_Sections.Count; i++)
                if (chain < ChainMax && !m_IsPipe[i] && !m_IsPipe[i - 1] && m_Sections[i].Lead == 0 && m_Sections[i].A - m_Sections[i - 1].B < ChainM)
                {
                    Follow(i, i - 1, (m_Sections[i].A - m_Sections[i - 1].B + 2f) / MovePerM);
                    chain++;
                }
                else
                    chain = 0;
        }

        /// <summary>A long row right after or before a halfpipe: its end at the pipe is a section for itself, and the skiers go apart from there
        /// inside the same gap.</summary>
        private void Widen()
        {
            var parts = new List<ClearSection>();
            var first = new int[m_Sections.Count];   // where a section's own part is now
            var heads = new List<int>();
            for (int i = 0; i < m_Sections.Count; i++)
            {
                ClearSection c = m_Sections[i];
                bool near = c.Pipe && !m_IsPipe[i] && !c.Spread;
                bool after = near && i > 0 && m_IsPipe[i - 1], before = near && i + 1 < m_Sections.Count && m_IsPipe[i + 1];
                float ends = (after ? 1f : 0f) + (before ? 1f : 0f);
                ClearSection main = c;
                if (ends > 0f && c.B - c.A > ends * (EntryM + SpreadM) + EntryM)
                {
                    main.Spread = true;
                    if (after)
                    {
                        ClearSection end = c;
                        end.B = c.A + EntryM;
                        end.After = main.Before = SpreadM;
                        main.A = end.B + SpreadM;
                        parts.Add(end);
                        heads.Add(i + c.Lead);
                    }
                    if (before)
                    {
                        main.B = c.B - EntryM - SpreadM;
                        main.After = SpreadM;
                    }
                    first[i] = parts.Count;
                    parts.Add(main);
                    heads.Add(i + c.Lead);
                    if (before)
                    {
                        ClearSection end = c;
                        end.A = c.B - EntryM;
                        end.Before = SpreadM;
                        parts.Add(end);
                        heads.Add(i + c.Lead);
                    }
                    continue;
                }
                first[i] = parts.Count;
                parts.Add(c);
                heads.Add(i + c.Lead);
            }
            for (int k = 0; k < parts.Count; k++)
            {
                ClearSection c = parts[k];
                if (c.Lead != 0)
                    c.Lead = c.Pipe ? first[heads[k]] - k : -1;
                parts[k] = c;
            }
            m_Sections.Clear();
            m_Sections.AddRange(parts);
        }

        /// <summary>How far aside the way from gap g of section a to the nearest gap of section b is (b follows a, or a follows b).</summary>
        private float Side(int a, ClearGap g, int b)
        {
            ClearSection p = m_Sections[a], q = m_Sections[b];
            float from = EndOf(p, b > a), to = EndOf(q, a > b), side = float.MaxValue;
            for (int k = q.Gap; k < q.Gap + q.Gaps; k++)
                side = math.min(side, math.max(m_Gaps[k].Lo + to - g.Hi - from, g.Lo + from - m_Gaps[k].Hi - to));
            return math.max(0f, side);
        }

        private static float EndOf(in ClearSection c, bool last) => SkierClear.TrackAt(c.Track, c.A, c.B, last ? c.B : c.A);

        /// <summary>Near the next and the last thing a skier is where the way there is short: a gap from which that way would be a sharp move
        /// is made narrower, or closed when the section has a better one. So the move begins before the first of them.</summary>
        private void ShortWays()
        {
            for (int i = m_Sections.Count - 2; i >= 0; i--)
                Shorten(i, i + 1);
            for (int i = 1; i < m_Sections.Count; i++)
                Shorten(i, i - 1);
        }

        private void Shorten(int i, int other)
        {
            ClearSection c = m_Sections[i], o = m_Sections[other];
            float d = m_Sections[math.max(i, other)].A - m_Sections[math.min(i, other)].B;
            if (m_IsPipe[i] || d > ChainM)
                return;
            float reach = math.max(MoveM, d + (m_IsPipe[other] ? PipeLowM : 0f)) / MovePerM;
            float shift = EndOf(o, i > other) - EndOf(c, other > i), lo = m_Gaps[o.Gap].Lo + shift - reach, hi = m_Gaps[o.Gap + o.Gaps - 1].Hi + shift + reach;
            var keep = new List<ClearGap>();
            bool left = false, right = false;   // something was cut off on this side
            for (int k = c.Gap; k < c.Gap + c.Gaps; k++)
            {
                ClearGap g = m_Gaps[k];
                bool ok = Side(i, g, other) <= reach;
                float gl = math.max(g.Lo, lo), gh = math.min(g.Hi, hi);
                ok &= gh - gl >= math.min(GapM, g.Hi - g.Lo);
                if (!ok)
                {
                    left |= keep.Count == 0;
                    right = true;
                    continue;
                }
                left |= keep.Count == 0 && gl > g.Lo;
                right = gh < g.Hi;
                g.Lo = gl;
                g.Hi = gh;
                keep.Add(g);
            }
            if (keep.Count == 0)
                return;
            for (int k = 0; k < keep.Count; k++)
            {
                ClearGap g = keep[k];
                if (k == 0 && left)
                    g.From = math.min(-FarM, g.Lo - 1f);
                if (k > 0)
                    g.From = 0.5f * (keep[k - 1].Hi + g.Lo);
                if (k + 1 < keep.Count)
                    g.To = 0.5f * (g.Hi + keep[k + 1].Lo);
                else if (right)
                    g.To = math.max(FarM, g.Hi + 1f);
                m_Gaps[c.Gap + k] = g;
            }
            c.Gaps = keep.Count;
            m_Sections[i] = c;
        }

        /// <summary>Room between two sections for a skier who moves over: MoveM, and more for a wide move. Only the low ends of a halfpipe and
        /// the air before and after a thing are given up for it.</summary>
        private void Room()
        {
            for (int i = 0; i + 1 < m_Sections.Count; i++)
            {
                ClearSection a = m_Sections[i], b = m_Sections[i + 1];
                float side = 0f, d = b.A - a.B;
                for (int k = a.Gap; k < a.Gap + a.Gaps; k++)
                    side = math.max(side, Side(i, m_Gaps[k], i + 1));
                float need = math.max(MoveM, MovePerM * side) - d;
                if (need <= 0f)
                    continue;
                float ga = m_IsPipe[i] ? PipeLowM : AlongM - 0.5f, gb = m_IsPipe[i + 1] ? PipeLowM : AlongM - 0.5f, share = math.min(1f, need / (ga + gb));
                a.B -= share * ga;
                b.A += share * gb;
                m_Sections[i] = a;
                m_Sections[i + 1] = b;
            }
        }

        /// <summary>One way beside a chain of pipes: a side that is too narrow at one of them is closed at all.</summary>
        private void SameSides(int from, int to)
        {
            bool left = true, right = true;
            for (int i = from; i <= to; i++)
                if (m_IsPipe[i])
                {
                    ClearSection c = m_Sections[i];
                    left &= m_Gaps[c.Gap].Hi < 0f;
                    right &= m_Gaps[c.Gap + c.Gaps - 1].Lo > 0f;
                }
            for (int i = from; i <= to; i++)
            {
                ClearSection c = m_Sections[i];
                if (!m_IsPipe[i])
                    continue;
                if (!left && c.Gaps > 1 && m_Gaps[c.Gap].Hi < 0f)
                {
                    c.Gap++;
                    c.Gaps--;
                    ClearGap g = m_Gaps[c.Gap];
                    g.From = -FarM;
                    m_Gaps[c.Gap] = g;
                }
                int last = c.Gap + c.Gaps - 1;
                if (!right && c.Gaps > 1 && m_Gaps[last].Lo > 0f)
                {
                    c.Gaps--;
                    ClearGap g = m_Gaps[last - 1];
                    g.To = FarM;
                    m_Gaps[last - 1] = g;
                }
                m_Sections[i] = c;
            }
        }

        private void Follow(int i, int head, float at, float awayM = 0f)
        {
            ClearSection c = m_Sections[i];
            c.Lead = head - i;
            c.LeadAt = at;
            c.Pipe = m_IsPipe[i + c.Lead];
            c.Spread = !m_IsPipe[i] && c.Pipe && awayM >= SpreadM;
            m_Sections[i] = c;
        }

        private float Widest(Run run)
        {
            float w = 0f;
            var gaps = new List<ClearGap>();
            if (GapsOf(run, default, 0f, GapM, gaps))
                foreach (ClearGap g in gaps)
                    w = math.max(w, g.Hi - g.Lo);
            return w;
        }

        /// <summary>Writes a section. A stretch with no way through is halved until its parts have one.</summary>
        private void Close(Run run)
        {
            var c = new ClearSection { A = run.From * m_Spine.Step - AlongM, B = run.To * m_Spine.Step + AlongM, UMin = float.MaxValue, Gap = m_Gaps.Count };
            for (int r = run.From; r <= run.To; r++)
            {
                c.UMin = math.min(c.UMin, Usable(r));
                c.UMax = math.max(c.UMax, Usable(r));
            }
            if (run.Pipe >= 0)
                c.Track = Axis(run, m_Pipes[run.Pipe], c.A, c.B);
            c.TrackMin = float.MaxValue;
            c.TrackMax = float.MinValue;
            for (int r = run.From; r <= run.To; r++)
            {
                float at = SkierClear.TrackAt(c.Track, c.A, c.B, r * m_Spine.Step);
                c.TrackMin = math.min(c.TrackMin, at);
                c.TrackMax = math.max(c.TrackMax, at);
                c.TrackMean += at / (run.To - run.From + 1);
            }
            var gaps = new List<ClearGap>();
            if (!GapsOf(run, c, 0f, GapM, gaps))
            {
                bool edge = GapsOf(run, c, SkiCarrierRules.EdgeMarginM - EdgeM, EdgeGapM, gaps);
                if (!edge && run.To - run.From >= 8)
                {
                    int mid = (run.From + run.To) / 2;
                    Close(new Run { From = run.From, To = mid, Pipe = run.Pipe });
                    Close(new Run { From = mid + 1, To = run.To, Pipe = run.Pipe });
                    return;
                }
                if (!edge)
                {
                    m_Shut++;
                    return;
                }
                m_Narrow++;
            }
            c.Gaps = gaps.Count;
            m_IsPipe.Add(run.Pipe >= 0);
            m_Gaps.AddRange(gaps);
            m_Sections.Add(c);
        }

        /// <summary>The free gaps of a stretch, from its section's track. False: no way through.</summary>
        private bool GapsOf(Run run, in ClearSection c, float overM, float leastM, List<ClearGap> gaps)
        {
            var taken = new List<float2>();
            float lo = float.MinValue, hi = float.MaxValue;
            for (int r = run.From; r <= run.To; r++)
            {
                float at = SkierClear.TrackAt(c.Track, c.A, c.B, r * m_Spine.Step), u = Usable(r) + overM;
                lo = math.max(lo, -u - at);
                hi = math.min(hi, u - at);
                if (m_Taken[r] != null)
                    foreach (float2 t in m_Taken[r])
                        taken.Add(t - at);
            }
            taken.Sort((a, b) => a.x.CompareTo(b.x));
            float free = lo, thingFrom = float.MinValue;   // where the free room begins; where the thing to its left begins
            bool first = true;
            void Free(float to, float next)
            {
                if (to - free >= leastM)
                    gaps.Add(new ClearGap { Lo = free, Hi = to, From = first ? float.MinValue : gaps.Count == 0 ? math.min(-FarM, free - 1f) : 0.5f * (thingFrom + free), To = next });
            }
            for (int i = 0; i < taken.Count;)
            {
                float2 t = taken[i++];
                while (i < taken.Count && taken[i].x <= t.y)
                    t.y = math.max(t.y, taken[i++].y);
                if (t.y <= free)
                    continue;
                if (t.x >= hi)
                    break;
                Free(math.min(t.x, hi), 0.5f * (t.x + t.y));
                free = t.y;
                thingFrom = t.x;
                first = false;
            }
            if (free < hi)
                Free(hi, float.MaxValue);
            if (gaps.Count > 0 && gaps[gaps.Count - 1].To < FarM)
            {
                ClearGap g = gaps[gaps.Count - 1];
                g.To = math.max(FarM, g.Hi + 1f);   // nothing beside the last thing: all lines of that side come over
                gaps[gaps.Count - 1] = g;
            }
            // every line takes one of them: a gap that was too small gives its lines to the nearer neighbor
            for (int i = 0; i < gaps.Count; i++)
            {
                ClearGap g = gaps[i];
                if (i + 1 < gaps.Count)
                {
                    ClearGap n = gaps[i + 1];
                    float mid = 0.5f * (g.Hi + n.Lo);
                    g.To = n.From = mid;
                    gaps[i + 1] = n;
                }
                gaps[i] = g;
            }
            return gaps.Count > 0;
        }

        /// <summary>The cubic through the pipe's axis, as offsets from the spine over [a, b].</summary>
        private float4 Axis(Run run, SnowcatPipe p, float a, float b)
        {
            var m = new double[4, 5];
            var across = new float2(-p.Axis.y, p.Axis.x);
            int count = 0;
            for (int r = run.From; r <= run.To; r++)
            {
                float2 t = m_Spine.Tan[r], right = new float2(t.y, -t.x), d = m_Spine.Pos[r] - p.Origin;
                float along = math.dot(d, p.Axis), slope = math.dot(right, across);
                if (along < -2f || along > p.LengthM + 2f || math.abs(slope) < 0.5f)
                    continue;
                double at = -math.dot(d, across) / slope, x = (r * m_Spine.Step - a) / (b - a), pi = 1.0;
                var v = new double[4];
                for (int i = 0; i < 4; i++, pi *= x)
                    v[i] = pi;
                for (int i = 0; i < 4; i++)
                {
                    for (int j = 0; j < 4; j++)
                        m[i, j] += v[i] * v[j];
                    m[i, 4] += v[i] * at;
                }
                count++;
            }
            if (count < 6)
                return default;
            for (int i = 0; i < 4; i++)
            {
                m[i, i] += 1e-9;
                for (int k = i + 1; k < 4; k++)
                {
                    double f = m[k, i] / m[i, i];
                    for (int j = i; j < 5; j++)
                        m[k, j] -= f * m[i, j];
                }
            }
            var x4 = new double[4];
            for (int i = 3; i >= 0; i--)
            {
                double s = m[i, 4];
                for (int j = i + 1; j < 4; j++)
                    s -= m[i, j] * x4[j];
                x4[i] = s / m[i, i];
            }
            return new float4((float)x4[0], (float)x4[1], (float)x4[2], (float)x4[3]);
        }
    }
}
