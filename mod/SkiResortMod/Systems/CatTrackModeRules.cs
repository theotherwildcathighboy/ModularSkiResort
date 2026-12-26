// Pure rules of the trail tool's Cat track mode (TrailStrokeToolSystem.Grade.cs, TrailSystem.TrackEarth.cs): the width range, the grade
// path from the spine, hard corners in the stroke, the order Create grades the pieces in, and the bookkeeping of the split solve per piece.
// One width over all pieces: TrailPending.OneWidth.
// Pure file: System + Unity.Mathematics only (net48 mod and the net8 host tests/TrailBatch CatTrackMode.cs, TB-CT1..TB-CT8).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class CatTrackModeRules
    {
        /// <summary>A turn of at least this many degrees between the stroke's last and next CornerArmM is a hard corner (a switchback).</summary>
        public const float CornerMinDeg = 60f;
        /// <summary>The arm (m of stroke) on each side of a point that the corner test measures the turn over.</summary>
        public const float CornerArmM = 8f;

        /// <summary>The one width of a cat track: the settings' range (GradeParams.MinTopWidthM..MaxTopWidthM, 8-32 m).</summary>
        public static float ClampWidth(float widthM) =>
            math.clamp(float.IsNaN(widthM) ? GradeParams.DefaultTopWidthM : widthM, GradeParams.MinTopWidthM, GradeParams.MaxTopWidthM);

        /// <summary>The one width of the road a built trail becomes: its mean width in the road's range, 8-12 m for Dig only.</summary>
        public static float RoadWidth(TrailShape s, bool digOnly)
        {
            float len = s == null ? 0f : TrailRules.LengthM(s);
            float w = ClampWidth(len > 0f ? TrailRules.AreaM2(s) / len : float.NaN);
            return digOnly ? math.min(w, GradeParams.NarrowMaxTopWidthM) : w;
        }

        /// <summary>The points the grade path runs through: the spine points, in order (GradePath.Build drops duplicates).</summary>
        public static List<float2> PathPoints(TrailShape s)
        {
            var l = new List<float2>(s == null ? 0 : s.Count);
            for (int i = 0; s != null && i < s.Count; i++)
                l.Add(s.Pos[i]);
            return l;
        }

        /// <summary>The order Create grades the pieces in: a piece whose end lies on another piece's corridor (TrailRules.CorridorsTouch) is
        /// graded after it, so its grade meets the other's bench. Two pieces that touch each other: the lower index first. Among free
        /// pieces the lower index first; a cycle falls back to the piece order. A permutation of 0..n-1.</summary>
        public static int[] JoinOrder(IReadOnlyList<TrailShape> pieces)
        {
            int n = pieces == null ? 0 : pieces.Count;
            var after = new List<int>[n];   // after[h] = the pieces graded after h
            var indeg = new int[n];
            for (int i = 0; i < n; i++)
                after[i] = new List<int>();
            for (int i = 0; i < n; i++)
            {
                TrailShape s = pieces[i];
                if (s == null || s.Count < 2)
                    continue;
                for (int h = 0; h < n; h++)
                {
                    if (h == i || pieces[h] == null || pieces[h].Count < 2 || after[h].Contains(i))
                        continue;
                    bool iOnH = EndOn(s, pieces[h]), hOnI = EndOn(pieces[h], s);
                    if (!iOnH || (hOnI && h > i))
                        continue;   // not a branch of h, or a mutual touch where i is the lower index (i goes first)
                    after[h].Add(i);
                    indeg[i]++;
                }
            }
            var order = new List<int>(n);
            var done = new bool[n];
            while (order.Count < n)
            {
                int next = -1;
                for (int i = 0; i < n && next < 0; i++)
                    if (!done[i] && indeg[i] == 0)
                        next = i;
                if (next < 0)
                    for (int i = 0; i < n && next < 0; i++)
                        if (!done[i])
                            next = i;   // a cycle: the piece order
                done[next] = true;
                order.Add(next);
                foreach (int b in after[next])
                    indeg[b]--;
            }
            return order.ToArray();
        }

        private static bool EndOn(TrailShape s, TrailShape host)
        {
            for (int e = 0; e < 2; e++)
            {
                int k = e == 0 ? 0 : s.Count - 1;
                float d = TrailRules.DistanceToSpine(host, s.Pos[k], out float _, out float hw);
                if (TrailRules.CorridorsTouch(d, hw, s.Width[k]))
                    return true;
            }
            return false;
        }

        /// <summary>The stroke smoothing of Cat track mode: TrailRules.Smooth, except that a hard corner (a turn of CornerMinDeg or more over
        /// CornerArmM on each side) is kept as drawn. The stroke is cut at each corner, each part smoothed on its own (ends fixed), and the
        /// corner point becomes a control node with TrailRules.PointCorner. Null when TrailRules.Smooth would give null.</summary>
        public static TrailShape SmoothCornered(IReadOnlyList<float3> raw)
        {
            List<float3> q = Resample(raw);
            if (q == null)
                return TrailRules.Smooth(raw);
            List<int> corners = Corners(q);
            if (corners.Count == 0)
                return TrailRules.Smooth(raw);
            var parts = new List<TrailShape>(corners.Count + 1);
            int from = 0;
            for (int c = 0; c <= corners.Count; c++)
            {
                int to = c < corners.Count ? corners[c] : q.Count - 1;
                List<float3> seg = q.GetRange(from, to - from + 1);
                TrailShape p = TrailRules.Smooth(seg) ?? TrailRules.Line(seg[0].xy, seg[seg.Count - 1].xy, seg[0].z);
                p.Pos[0] = seg[0].xy;
                p.Pos[p.Count - 1] = seg[seg.Count - 1].xy;
                parts.Add(p);
                from = to;
            }
            int total = 1;
            foreach (TrailShape p in parts)
                total += p.Count - 1;
            var r = new TrailShape(math.min(total, TrailRules.MaxPoints));
            int at = 0;
            for (int c = 0; c < parts.Count; c++)
            {
                TrailShape p = parts[c];
                for (int k = c == 0 ? 0 : 1; k < p.Count && at < r.Count; k++, at++)
                {
                    r.Pos[at] = p.Pos[k];
                    r.Width[at] = p.Width[k];
                    r.Flags[at] = p.Flags[k];
                    if (k == p.Count - 1 && c < parts.Count - 1)
                        r.Flags[at] = TrailRules.PointControl | TrailRules.PointCorner;
                }
            }
            return r;
        }

        /// <summary>A pending trail piece made a cat track piece (Trail -> Cat track mode): every point at <paramref name="widthM"/>, and the
        /// spine point nearest each hard corner of the piece (Corners, as a stroke's) a control node with TrailRules.PointCorner. The
        /// points do not move. The same object when nothing changes.</summary>
        public static TrailShape ToCatTrack(TrailShape s, float widthM)
        {
            if (s == null || s.Count < 2)
                return s;
            var raw = new List<float3>(s.Count);
            for (int i = 0; i < s.Count; i++)
                raw.Add(new float3(s.Pos[i], s.Width[i]));
            var mark = new List<int>();
            List<float3> q = Resample(raw);
            if (q != null)
                foreach (int c in Corners(q))
                {
                    int best = -1;
                    float bestD = float.MaxValue;
                    for (int k = 1; k < s.Count - 1; k++)
                    {
                        float d = math.distancesq(s.Pos[k], q[c].xy);
                        if (d < bestD)
                        {
                            bestD = d;
                            best = k;
                        }
                    }
                    if (best > 0 && (s.Flags[best] & TrailRules.PointCorner) == 0 && !mark.Contains(best))
                        mark.Add(best);
                }
            bool sameWidth = true;
            for (int i = 0; i < s.Count && sameWidth; i++)
                sameWidth = s.Width[i] == widthM;
            if (sameWidth && mark.Count == 0)
                return s;
            TrailShape r = TrailEditRules.Copy(s);
            for (int i = 0; i < r.Count; i++)
                r.Width[i] = widthM;
            foreach (int k in mark)
                r.Flags[k] |= TrailRules.PointControl | TrailRules.PointCorner;
            return r;
        }

        /// <summary>The raw samples every TrailRules.SmoothStepM of arc (x, z, size). Null when shorter than two steps.</summary>
        private static List<float3> Resample(IReadOnlyList<float3> raw)
        {
            if (raw == null || raw.Count < 2)
                return null;
            var arc = new float[raw.Count];
            for (int i = 1; i < raw.Count; i++)
                arc[i] = arc[i - 1] + math.distance(raw[i - 1].xy, raw[i].xy);
            float len = arc[arc.Length - 1];
            if (!(len >= TrailRules.SmoothStepM * 2f))
                return null;
            int m = (int)math.ceil(len / TrailRules.SmoothStepM) + 1;
            var q = new List<float3>(m);
            int seg = 0;
            for (int k = 0; k < m; k++)
            {
                float t = math.min(len, k * TrailRules.SmoothStepM);
                while (seg < raw.Count - 2 && arc[seg + 1] < t)
                    seg++;
                float f = math.saturate((t - arc[seg]) / math.max(1e-4f, arc[seg + 1] - arc[seg]));
                q.Add(math.lerp(raw[seg], raw[seg + 1], f));
            }
            return q;
        }

        /// <summary>The hard corners of a resampled stroke: per run of points that turn CornerMinDeg or more, the sharpest one; corners
        /// closer than two arms keep the sharper one; none within one arm of an end.</summary>
        internal static List<int> Corners(List<float3> q)
        {
            var found = new List<int>();
            var turn = new List<float>();
            int w = math.max(2, (int)math.round(CornerArmM / TrailRules.SmoothStepM));
            int runBest = -1;
            float runAngle = 0f;
            for (int k = w; k <= q.Count - 1 - w + 1; k++)
            {
                float angle = -1f;
                if (k <= q.Count - 1 - w)
                {
                    float2 a = math.normalizesafe(q[k].xy - q[k - w].xy), b = math.normalizesafe(q[k + w].xy - q[k].xy);
                    angle = math.degrees(math.acos(math.clamp(math.dot(a, b), -1f, 1f)));
                }
                if (angle >= CornerMinDeg)
                {
                    if (runBest < 0 || angle > runAngle)
                    {
                        runBest = k;
                        runAngle = angle;
                    }
                    continue;
                }
                if (runBest < 0)
                    continue;
                if (found.Count > 0 && runBest - found[found.Count - 1] < 2 * w)
                {
                    if (runAngle > turn[turn.Count - 1])
                    {
                        found[found.Count - 1] = runBest;
                        turn[turn.Count - 1] = runAngle;
                    }
                }
                else
                {
                    found.Add(runBest);
                    turn.Add(runAngle);
                }
                runBest = -1;
            }
            return found;
        }

        /// <summary>The trail Create builds for a solved piece: FromLine of the graded center line at the piece's width (DESIGN 3.A.3).
        /// Kept on the entry, so the dock, the readout and the apply price the same shape. Null before the quick solve.</summary>
        public static TrailShape BuiltShape(TrackPieceGrade e)
        {
            if (e == null || e.Path == null)
                return null;
            float w = (e.PlanParams ?? e.Params).TopWidthM;
            if (e.Built == null || !ReferenceEquals(e.BuiltFrom, e.Path) || e.BuiltWidthM != w)
            {
                e.Built = TrailEditRules.FromLine(e.Path.Xz, w);
                e.BuiltFrom = e.Path;
                e.BuiltWidthM = w;
            }
            return e.Built;
        }

        /// <summary>The shape a piece is priced on: its built shape when <paramref name="e"/> is the solve of <paramref name="piece"/>,
        /// else the piece itself (not solved yet, Trail mode, a drag preview).</summary>
        public static TrailShape PricedShape(TrailShape piece, TrackPieceGrade e) =>
            e != null && ReferenceEquals(e.Shape, piece) ? BuiltShape(e) ?? piece : piece;

        /// <summary>Same knobs: a piece's solve stays valid only for the params it was solved with.</summary>
        public static bool SameParams(GradeParams a, GradeParams b) =>
            a != null && b != null && a.MaxGrade == b.MaxGrade && a.TopWidthM == b.TopWidthM && a.CutRun == b.CutRun && a.FillRun == b.FillRun &&
            a.Mode == b.Mode && a.NoFill == b.NoFill;

        /// <summary>The world a solve was made on: the trails' version, the terrain epoch and the city limits (TrailSystem.LandRevision: a map
        /// tile was bought). A change re-solves every piece.</summary>
        public static long WorldStamp(int trailsVersion, int terrainEpoch, int landRevision = 0) =>
            (((long)trailsVersion << 32) | (uint)terrainEpoch) ^ ((long)landRevision << 48);

        /// <summary>The pending pieces after a graded create reported <paramref name="r"/>. <paramref name="sent"/> = the pending pieces of
        /// that create, in join order. The built ones (the first r.Built) leave the pending trail. Every other piece stays.
        /// <paramref name="focus"/> = the pending index of the refused or failed piece (0 when none is named). True when nothing is left.</summary>
        public static bool AfterCreate(TrailPending pending, IReadOnlyList<TrailShape> sent, CatTracksResult r, out int focus)
        {
            focus = 0;
            int n = sent == null ? 0 : sent.Count;
            var built = new List<TrailShape>(n);
            for (int i = 0; i < math.min(r.Built, n); i++)
                built.Add(sent[i]);
            pending.RemoveBuilt(built);
            if (r.Failed >= 0 && r.Failed < n)
                for (int i = 0; i < pending.Count; i++)
                    if (ReferenceEquals(pending[i], sent[r.Failed]))
                    {
                        focus = i;
                        break;
                    }
            return pending.Count == 0;
        }
    }

    /// <summary>What a graded create reported (TrailSystem.ApplyCatTracks): Built = the pieces graded and built, a prefix of the join
    /// order. Failed = the join index of the refused or failed piece, -1 when no piece is named (the money, the heightmap gate, success).</summary>
    public struct CatTracksResult
    {
        public int Seq, Built, Failed;
    }

    /// <summary>The Ctrl + wheel width of Cat track mode. The brush follows each tick. The pieces take the width once the wheel has
    /// rested RestFrames updates, so a wheel spin re-solves the pieces once, not per tick. The standard profile and Dig only have one each.</summary>
    public sealed class WheelWidth
    {
        public const int RestFrames = 8;
        private readonly float m_Min, m_Max;
        private int m_Rest;
        /// <summary>The brush ring's width (each tick) and the pieces' width (after the rest).</summary>
        public float Shown { get; private set; }
        public float Applied { get; private set; }

        public WheelWidth(float minM = GradeParams.MinTopWidthM, float maxM = GradeParams.MaxTopWidthM, float startM = GradeParams.DefaultTopWidthM)
        {
            m_Min = minM;
            m_Max = maxM;
            Reset(startM);
        }

        private float Clamp(float widthM) => math.clamp(CatTrackModeRules.ClampWidth(widthM), m_Min, m_Max);

        public void Reset(float widthM)
        {
            Shown = Applied = Clamp(widthM);
            m_Rest = 0;
        }

        public void Spin(float factor)
        {
            Shown = Clamp(Shown * factor);
            m_Rest = RestFrames;
        }

        /// <summary>One update. True when the pieces' width changed now.</summary>
        public bool Tick()
        {
            if (m_Rest == 0 || --m_Rest > 0 || Applied == Shown)
                return false;
            Applied = Shown;
            return true;
        }
    }

    /// <summary>The grade of one pending piece: the quick solve (path, profile), then the full one (raster, guard, outline).</summary>
    public sealed class TrackPieceGrade
    {
        public TrailShape Shape;
        public GradeParams Params;
        /// <summary>The world stamp of the solve (CatTrackModeRules.WorldStamp).</summary>
        public long World;
        public GradePath Path;
        public GradeProfile Prof;
        public GradeRaster Raster;
        public GradeParams PlanParams;
        public GradeGuardKind Guard;
        public float2 GuardAt;
        public float2[] Ring;
        /// <summary>What the profile asks skiers to climb on foot, and the warning's text (empty: none). Never a refusal.</summary>
        public TrackClimb Climb = TrackClimb.None;
        public GradeMsg ClimbMsg;
        /// <summary>The quick solve ran (Path and Prof set, or a guard that stops it).</summary>
        public bool Quick;
        /// <summary>The full solve is still out: debounced until DueTicks, then on the worker.</summary>
        public bool Checking;
        public long DueTicks;
        /// <summary>The engine's inputs of the full solve and the overlay (the tool's own types).</summary>
        public object Ctx, Draw;
        /// <summary>CatTrackModeRules.BuiltShape's cache: the shape, and the path and width it was made from.</summary>
        public TrailShape Built;
        public GradePath BuiltFrom;
        public float BuiltWidthM;
        /// <summary>The terrain cannot be graded here (the heightmap gate, no heights).</summary>
        public bool NoGrading;

        /// <summary>Fully solved, feasible, no guard, with an outline: Create may grade it.</summary>
        public bool Ok => Quick && !Checking && Prof != null && Prof.Feasible && Guard == GradeGuardKind.None && Ring != null;
    }

    /// <summary>The split solve's bookkeeping over the pending pieces. An entry belongs to one piece object (pieces are never changed in
    /// place) and one set of params. Sync keeps an entry while both hold, else makes a new one (a quick solve is due). One worker job at a
    /// time (InFlight): a job whose entry left the book is canceled, and its result is dropped (Take).</summary>
    public sealed class TrackSolveBook
    {
        private readonly List<TrackPieceGrade> m_Entries = new List<TrackPieceGrade>();

        public IReadOnlyList<TrackPieceGrade> Entries => m_Entries;
        public int Count => m_Entries.Count;
        public TrackPieceGrade this[int i] => m_Entries[i];
        public TrackPieceGrade InFlight { get; private set; }
        public GradeCancel Cancel { get; private set; }
        /// <summary>Results dropped as stale or canceled, and jobs canceled (the dev status, TB-CT5).</summary>
        public int Dropped, Canceled;

        /// <summary>The entries follow <paramref name="pieces"/> with <paramref name="p"/>. True when an entry is new (a quick solve is
        /// due). The job of an entry that left is canceled.</summary>
        public bool Sync(IReadOnlyList<TrailShape> pieces, GradeParams p, long world = 0)
        {
            bool fresh = false;
            var next = new List<TrackPieceGrade>(pieces == null ? 0 : pieces.Count);
            for (int i = 0; pieces != null && i < pieces.Count; i++)
            {
                TrackPieceGrade e = null;
                foreach (TrackPieceGrade o in m_Entries)
                    if (ReferenceEquals(o.Shape, pieces[i]) && CatTrackModeRules.SameParams(o.Params, p) && o.World == world)
                    {
                        e = o;
                        break;
                    }
                if (e == null)
                {
                    e = new TrackPieceGrade { Shape = pieces[i], Params = p, World = world };
                    fresh = true;
                }
                next.Add(e);
            }
            bool same = next.Count == m_Entries.Count;
            for (int i = 0; same && i < next.Count; i++)
                same = ReferenceEquals(next[i], m_Entries[i]);
            if (!same)
            {
                m_Entries.Clear();
                m_Entries.AddRange(next);
                if (InFlight != null && !m_Entries.Contains(InFlight))
                    CancelJob();
            }
            return fresh;
        }

        /// <summary>Every entry goes and the job in flight is canceled (a close, a mode switch, Cancel, a load, Create).</summary>
        public void Clear()
        {
            CancelJob();
            m_Entries.Clear();
        }

        private void CancelJob()
        {
            if (InFlight == null)
                return;
            Cancel?.Request();
            Canceled++;
            InFlight = null;
            Cancel = null;
        }

        /// <summary>The first entry whose full solve is due at <paramref name="nowTicks"/>, while no job is in flight; else null.</summary>
        public TrackPieceGrade NextDue(long nowTicks)
        {
            if (InFlight != null)
                return null;
            foreach (TrackPieceGrade e in m_Entries)
                if (e.Quick && e.Checking && nowTicks >= e.DueTicks)
                    return e;
            return null;
        }

        public void Launch(TrackPieceGrade e, GradeCancel cancel)
        {
            InFlight = e;
            Cancel = cancel;
        }

        /// <summary>A finished job of <paramref name="e"/>: true when its result is the plan of a piece still in the book.</summary>
        public bool Take(TrackPieceGrade e, bool canceled)
        {
            if (ReferenceEquals(InFlight, e))
            {
                InFlight = null;
                Cancel = null;
            }
            bool ok = e != null && !canceled && m_Entries.Contains(e);
            if (!ok)
                Dropped++;
            return ok;
        }
    }
}
