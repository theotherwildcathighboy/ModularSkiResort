// The trail tool's Cat track mode, the partial of TrailStrokeToolSystem. The player draws strokes as in Trail mode; the pending pieces
// are cat tracks: kind TrailCatTrack, two-way, one width (the CatTrackWidthM setting at the mode's start, Ctrl + wheel 8-32 m; the Ski
// way's own width), no edge handles, hard corners kept (CatTrackModeRules.SmoothCornered).
//   * Preview: each piece solves its grade (the pure solver, CatTrackGrade.cs). The quick solve (path, ground, obstacles, profile) runs on
//     the piece's revision; the full solve (raster, crossed-run bands, guards, outline) runs DebounceMs later on a worker, one job at a
//     time, from a copy of the heights (HeightSnapshot). A newer piece, a mode switch, Cancel, a close or a load cancels the job and drops
//     its result (TrackSolveBook). This file only reads heights: the obstacles and inputs come from TrailSystem.TrackEarth.cs.
//   * Overlay (through the draw job's queue): the grade class along each piece, the cut and fill ticks, a ring at a guard.
//   * Create: every piece fully solved now (the job of its revision, or the same solve inline); a piece infeasible or guarded refuses
//     with its reason and nothing is queued. Else ONE request, the pieces in join order (CatTrackModeRules.JoinOrder), and TrailSystem
//     grades and builds them in one PostTool apply.
// Logs: "Trail tool [grade]" per mode change, solve and refusal; one "[cost]" line per full solve.
// Engine notes: EngineNotes/TrailStrokeToolSystem.Grade.md

using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Colossal.Mathematics;
using Game.Rendering;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private const double GradeDebounceMs = 150.0;   // the full solve starts this long after a piece's last change
        private static readonly UnityEngine.Color GuardColor = new UnityEngine.Color(0.95f, 0.15f, 0.15f, 0.95f);
        private static readonly UnityEngine.Color[] GradeColors =
        {
            new UnityEngine.Color(0.25f, 0.85f, 0.35f, 0.9f),   // within the limit
            new UnityEngine.Color(1.0f, 0.75f, 0.15f, 0.9f),    // up to 5 points over
            new UnityEngine.Color(0.95f, 0.2f, 0.2f, 0.95f),    // beyond
        };

        /// <summary>What the quick solve hands to the full one.</summary>
        private sealed class SolveCtx
        {
            public GradeMap Map;
            public float[] Ground;
            public int4 Rect;
            public float Reach;
            public GradeObstacles Obstacles;
            public double QuickMs;
            public long EditTicks;
        }

        /// <summary>A piece's grade overlay (world segments, colors, widths), built when its solve changes.</summary>
        private sealed class GradeLines
        {
            public readonly List<Line3.Segment> Seg = new List<Line3.Segment>();
            public readonly List<UnityEngine.Color> Color = new List<UnityEngine.Color>();
            public readonly List<float> Width = new List<float>();
        }

        /// <summary>The tool draws cat tracks (the dock's Mode row).</summary>
        internal bool CatTrackMode { get; private set; }
        /// <summary>The Ski way profile (narrow, cut only). Off at each load.</summary>
        internal bool SkiWay { get; private set; }
        private float m_CatWidthM = GradeParams.DefaultTopWidthM;
        /// <summary>The one width of every piece: the Ski way's, or the mode's (8-32 m).</summary>
        internal float CatWidthM => SkiWay ? GradeParams.NarrowTopWidthM : m_CatWidthM;
        /// <summary>The kind and flags Create builds: the dock's, or a two-way cat track.</summary>
        internal byte BuildKind => CatTrackMode ? TrailRules.TrailCatTrack : Kind;
        internal int BuildFlags => CatTrackMode ? TrailRules.FlagTwoWay : Flags;

        private readonly TrackSolveBook m_Book = new TrackSolveBook();
        private GradeParams m_BookParams;
        private int m_BookRevision = -1;
        private Task<GradeSolveResult> m_GradeTask;
        private TrackPieceGrade m_GradeTaskOf;
        private GradeSnapshotProbe m_GradeProbe;
        private double m_GradeSnapMs;

        /// <summary>Quick and full solves this load (dev / bridge).</summary>
        internal int GradeQuickSolves, GradeFullSolves;

        /// <summary>The grade of the piece the readout shows (null without Cat track mode or pieces).</summary>
        internal TrackPieceGrade FocusGrade => CatTrackMode && m_Book.Count > 0 ? m_Book[math.clamp(m_FocusPiece, 0, m_Book.Count - 1)] : null;

        // ------------------------------------------------------------------------------------------------------------ mode

        /// <summary>Opens the tool in Cat track mode (the hub's Mode row).</summary>
        internal string ActivateCatTrack(string source)
        {
            SetAreaMode(false, source);
            ParkClosed();
            string r = Activate(0f, source);
            if (Active)
                SetCatTrackMode(true, source);
            return r + (Active ? ", cat track" : "");
        }

        private void SetCatTrackMode(bool on, string source)
        {
            if (CatTrackMode == on)
                return;
            Closed();
            CatTrackMode = on;
            if (on)
                m_CatWidthM = CatTrackModeRules.ClampWidth(Mod.Settings?.CatTrackWidthM ?? GradeParams.DefaultTopWidthM);
            Mod.Log.Info($"{Tag} [mode] {(on ? $"cat track, {CatWidthM:F0} m{(SkiWay ? ", Ski way" : "")}; {GradeParamsNow().Describe()}" : "trail")} ({source})");
        }

        /// <summary>The Ski way (the dock's check): the pieces re-solve with its params.</summary>
        internal string SetSkiWay(bool on, string source)
        {
            if (SkiWay != on)
            {
                SkiWay = on;
                Mod.Log.Info($"{Tag} [grade] Ski way {(on ? "on" : "off")}: {GradeParamsNow().Describe()} ({source})");
            }
            return "ski way " + (on ? "on" : "off");
        }

        /// <summary>Ctrl + wheel in Cat track mode: the one width within 8-32 m (the Ski way keeps its own).</summary>
        private void CatWheel(float factor)
        {
            if (!SkiWay)
                m_CatWidthM = CatTrackModeRules.ClampWidth(m_CatWidthM * factor);
        }

        /// <summary>The settings' grade knobs (Options are in degrees; 14 = 25 %), at the mode's width or as the Ski way.</summary>
        private GradeParams GradeParamsNow()
        {
            var p = new GradeParams();
            var s = Mod.Settings;
            if (s != null)
            {
                p.MaxGrade = DisplayUnits.CatTrackMaxGrade(s.CatTrackGradeMaxDeg);
                p.CutRun = math.clamp(s.CatTrackGradeCutRun, 1f, 3f);
                p.FillRun = math.clamp(s.CatTrackGradeFillRun, 1f, 4f);
                p.Mode = s.CatTrackGradeConstant ? GradeProfileMode.ConstantGrade : GradeProfileMode.FollowGround;
            }
            if (SkiWay)
                return GradeParams.SkiWay(p);
            p.TopWidthM = m_CatWidthM;
            return p;
        }

        /// <summary>The stroke's shape: hard corners kept in Cat track mode, the trail's smoothing otherwise.</summary>
        private TrailShape SmoothStroke(List<float3> raw) => CatTrackMode ? CatTrackModeRules.SmoothCornered(raw) : TrailRules.Smooth(raw);

        /// <summary>Every solve dropped and the job in flight canceled (DropPending: Create, Cancel, a close, a mode switch, a load).</summary>
        private void GradeClosed()
        {
            m_Book.Clear();
            m_BookRevision = -1;
            m_BookParams = null;
        }

        // ------------------------------------------------------------------------------------------------------------ the solve

        /// <summary>Every update in Cat track mode: one width, the book follows the pieces and the params (a new entry: its quick solve), a
        /// finished job is taken, a due full solve starts.</summary>
        private void UpdateGrade()
        {
            PollGrade();
            if (!CatTrackMode)
                return;
            m_Pending.OneWidth(CatWidthM);
            GradeParams p = GradeParamsNow();
            if (m_BookRevision != m_Pending.Revision || !CatTrackModeRules.SameParams(p, m_BookParams))
            {
                m_BookRevision = m_Pending.Revision;
                m_BookParams = p;
                if (m_Book.Sync(m_Pending.Pieces, p))
                    foreach (TrackPieceGrade e in m_Book.Entries)
                        if (!e.Quick)
                            SolveQuick(e);
            }
            if (m_GradeTask == null && m_Mode == Mode.Idle)
            {
                TrackPieceGrade due = m_Book.NextDue(System.Diagnostics.Stopwatch.GetTimestamp());
                if (due != null)
                    LaunchFull(due);
            }
        }

        private void SolveQuick(TrackPieceGrade e)
        {
            e.Quick = true;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            if (!hd.isCreated || !m_Trails.TrackMap(out GradeMap map, out string _))
            {
                e.NoGrading = true;
                return;
            }
            GradeParams p = e.Params;
            GradePath path = GradePath.Build(CatTrackModeRules.PathPoints(e.Shape), p.SampleStepM);
            if (path == null)
                return;
            // the centerline ground, or the lowest ground across the Ski way's top: the full solve takes the same array
            float[] ground = GradeInput.SolveGround(path, p, xz => TerrainUtils.SampleHeight(ref hd, new float3(xz.x, 0f, xz.y)));
            // the rect and the obstacles before the profile: in a crossed run the profile is held to that run's ground
            bool haveRect = GradeRaster.Bounds(map, path, null, p, out int4 rect, out float reach);
            bool tooLarge = haveRect && GradeRaster.TooLarge(rect);
            GradeObstacles obs = haveRect && !tooLarge ? m_Trails.TrackObstacles(map, rect) : new GradeObstacles();
            e.Path = path;
            e.Prof = haveRect && !tooLarge ? GradeSolver.QuickProfile(path, ground, p, obs.Runs) : GradeProfile.Solve(path, ground, p);
            GradeQuickSolves++;
            BuildGradeLines(e);
            if (!haveRect || tooLarge)
            {
                e.Guard = haveRect ? GradeGuardKind.TooLarge : GradeGuardKind.OffMap;
                Mod.Log.Info($"{Tag} [grade] piece of {path.LengthM:F0} m: {e.Guard}, no raster");
                return;
            }
            e.Ctx = new SolveCtx
            {
                Map = map, Ground = ground, Rect = rect, Reach = reach, Obstacles = obs, QuickMs = SkiFrameCost.Ms(t0),
                EditTicks = System.Diagnostics.Stopwatch.GetTimestamp(),
            };
            e.Checking = true;
            e.DueTicks = ((SolveCtx)e.Ctx).EditTicks + (long)(GradeDebounceMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
        }

        private bool SolveInput(TrackPieceGrade e, SolveCtx c, bool snapshot, out GradeSolveInput input, out GradeSnapshotProbe probe) =>
            m_Trails.TrackSolveInput(c.Map, e.Path, c.Ground, e.Params, c.Rect, c.Reach, c.Obstacles, snapshot, out input, out probe);

        private void LaunchFull(TrackPieceGrade e)
        {
            var c = (SolveCtx)e.Ctx;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!SolveInput(e, c, true, out GradeSolveInput input, out GradeSnapshotProbe probe))
            {
                RunInline(e, "no snapshot", engine: true);
                return;
            }
            m_GradeSnapMs = SkiFrameCost.Ms(t0);
            var cancel = new GradeCancel();
            input.Cancel = cancel;
            m_Book.Launch(e, cancel);
            m_GradeTaskOf = e;
            m_GradeProbe = probe;
            m_GradeTask = Task.Run(() => GradeSolver.Run(input));
        }

        /// <summary>A finished job: its result when its piece is still in the book, else dropped (stale or canceled).</summary>
        private void PollGrade()
        {
            if (m_GradeTask == null || !m_GradeTask.IsCompleted)
                return;
            Task<GradeSolveResult> task = m_GradeTask;
            TrackPieceGrade e = m_GradeTaskOf;
            GradeSnapshotProbe probe = m_GradeProbe;
            m_GradeTask = null;
            m_GradeTaskOf = null;
            m_GradeProbe = null;
            GradeSolveResult res = task.GetAwaiter().GetResult();   // a faulted job rethrows here: the tool's catch disables it
            if (!m_Book.Take(e, res.Canceled))
            {
                if (SkiResortSettings.DiagnosticsOn)
                    Mod.Log.Info($"{Tag} [cost] grade job dropped (stale or canceled; {m_Book.Dropped} this load)");
                return;
            }
            if (probe.Misses > 0)
            {
                Mod.Log.Info($"{Tag} [grade] the snapshot was read outside its rect {probe.Misses} time(s): solving again on the engine's sampler");
                RunInline(e, "snapshot missed", engine: true);
                return;
            }
            ApplyFull(e, res, "worker", m_GradeSnapMs, probe);
        }

        /// <summary>The full solve on the main thread (Create's path and the fallback): the snapshot first, the engine's sampler when it
        /// cannot be taken or was read outside (<paramref name="engine"/> skips it).</summary>
        private void RunInline(TrackPieceGrade e, string why, bool engine)
        {
            var c = (SolveCtx)e.Ctx;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!engine && SolveInput(e, c, true, out GradeSolveInput input, out GradeSnapshotProbe probe))
            {
                double snapMs = SkiFrameCost.Ms(t0);
                GradeSolveResult res = GradeSolver.Run(input);
                if (probe.Misses == 0)
                {
                    ApplyFull(e, res, "inline, " + why, snapMs, probe);
                    return;
                }
            }
            if (!SolveInput(e, c, false, out GradeSolveInput eng, out GradeSnapshotProbe _))
            {
                e.Checking = false;
                e.NoGrading = true;
                return;
            }
            ApplyFull(e, GradeSolver.Run(eng), "engine, " + why, 0d, null);
        }

        /// <summary>Create: the piece's full solve now (waits for its job, or runs the same solve inline).</summary>
        private void FinishGradeNow(TrackPieceGrade e)
        {
            if (m_GradeTask != null && ReferenceEquals(m_GradeTaskOf, e))
            {
                try { m_GradeTask.Wait(); } catch (System.AggregateException) { /* PollGrade rethrows it */ }
                PollGrade();
            }
            if (e.Checking)
                RunInline(e, "before create", engine: false);
        }

        private void ApplyFull(TrackPieceGrade e, GradeSolveResult res, string mode, double snapMs, GradeSnapshotProbe probe)
        {
            var c = (SolveCtx)e.Ctx;
            e.Prof = res.Prof;
            e.Raster = res.Raster;
            e.PlanParams = res.PlanParams;
            e.Guard = res.Guard;
            e.GuardAt = res.GuardAt;
            e.Ring = res.Ring;
            e.Checking = false;
            GradeFullSolves++;
            BuildGradeLines(e);
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "{0} [grade] {1}: {2}; {3}; guard {4}{5}; outline {6}; {7}; [cost] main {8:F1} ms (quick {9:F1}, snapshot {10:F1}), solve {11:F1} ms " +
                "(raster {12:F1}, guards {13:F1}, outline {14:F1}), rect {15} x {16}{17}; edit to result {18:F0} ms{19}",
                Tag, mode, res.Prof.Feasible ? "feasible" : $"INFEASIBLE (shortfall {res.Prof.ShortfallM:F0} m)",
                GradeInput.Describe(e.Path, res.Prof, res.Raster, e.Params), e.Guard,
                e.Guard != GradeGuardKind.None ? $" at ({e.GuardAt.x:F0}, {e.GuardAt.y:F0})" : string.Empty,
                e.Ring != null ? e.Ring.Length + " node(s)" : "none", res.Raster.Describe(), c.QuickMs + snapMs, c.QuickMs, snapMs, res.TotalMs,
                res.RasterMs, res.GuardMs, res.RingMs, c.Rect.z, c.Rect.w, res.Crossing ? $", crossed run(s), allowance {res.Allowance:F1} m" : string.Empty,
                SkiFrameCost.Ms(c.EditTicks), probe != null ? $"; snapshot vs engine height max {probe.ParityM:F3} m" : string.Empty));
        }

        // ------------------------------------------------------------------------------------------------------------ create

        /// <summary>CreatePending in Cat track mode (the trail rules and the money passed, <paramref name="fee"/> = the total): every
        /// piece fully solved, any piece infeasible or guarded refuses with its reason (nothing queued); else one graded create.</summary>
        private string CreateCatTracks(int fee, string source)
        {
            UpdateGrade();   // the book holds every piece as it is now
            int n = m_Pending.Count;
            for (int i = 0; i < n; i++)
            {
                TrackPieceGrade e = m_Book[i];
                FinishGradeNow(e);
                GradeMsg why = e.NoGrading || e.Prof == null ? GradeMsg.Of("NO_GRADING")
                    : e.Guard != GradeGuardKind.None ? GradeGuards.Reason(e.Guard)
                    : !e.Prof.Feasible ? GradeMsg.Of("TOO_STEEP", ("SHORT", math.ceil(e.Prof.ShortfallM)))
                    : e.Ring == null ? GradeGuards.Reason(GradeGuardKind.RunShape) : GradeMsg.Empty;
                if (why.IsEmpty)
                    continue;
                m_FocusPiece = i;
                m_Trails.SayGrade(why);
                Mod.Log.Info($"{Tag} [grade] create refused: piece {i + 1}/{n}: {why.Key} (guard {e.Guard}, feasible {e.Prof?.Feasible}) ({source})");
                return "refused: " + why.Key;
            }
            int[] order = CatTrackModeRules.JoinOrder(m_Pending.Pieces);
            var pieces = new List<TrailSystem.TrackPiece>(n);
            foreach (int i in order)
            {
                TrackPieceGrade e = m_Book[i];
                pieces.Add(new TrailSystem.TrackPiece { Shape = m_Pending[i], Path = e.Path, Prof = e.Prof, Params = e.PlanParams ?? e.Params, Joins = JoinsOfPiece(i) });
            }
            m_Trails.RequestCatTracks(pieces, $"stroke {Strokes} ({source})");
            PendingCreated++;
            Mod.Log.Info($"{Tag} [pending] create: {n} cat track piece(s), join order {string.Join(" ", order)}, fee {fee}, {PendingJoins.Count} loose end(s) " +
                         $"of built trails join it; graded at the next PostTool ({source})");
            DropPending();
            return $"created {n} cat track piece(s), fee {fee}";
        }

        // ------------------------------------------------------------------------------------------------------------ overlay

        /// <summary>A piece's overlay: the grade class along the centerline in runs of 4 samples, a cut or fill tick on both edges every 3
        /// samples (length = the depth times its slope run).</summary>
        private static void BuildGradeLines(TrackPieceGrade e)
        {
            var g = new GradeLines();
            e.Draw = g;
            GradePath path = e.Path;
            GradeProfile prof = e.Prof;
            GradeParams p = e.PlanParams ?? e.Params;
            if (path == null || prof == null)
                return;
            float hw = 0.5f * p.TopWidthM;
            for (int i = 0; i < path.Count - 1; i += 4)
            {
                int j = math.min(i + 4, path.Count - 1), cls = 0;
                for (int k = i; k < j; k++)
                    cls = math.max(cls, GradeProfile.GradeClass(math.abs(prof.SegGrade[k]), p.MaxGrade));
                Add(g, P(path, prof, i, 0f), P(path, prof, j, 0f), GradeColors[cls], 3f);
            }
            for (int i = 0; i < path.Count; i += 3)
            {
                float depth = prof.Ground[i] - prof.Y[i];
                if (math.abs(depth) < EarthTickMinM)
                    continue;
                bool cut = depth > 0f;
                float len = math.clamp(math.abs(depth) * (cut ? p.CutRun : p.FillRun), 1f, 12f);
                UnityEngine.Color c = cut ? EarthCutColor : EarthFillColor;
                Add(g, P(path, prof, i, hw), P(path, prof, i, hw + len), c, 0.6f);
                Add(g, P(path, prof, i, -hw), P(path, prof, i, -hw - len), c, 0.6f);
            }
        }

        private static float3 P(GradePath path, GradeProfile prof, int i, float lateral)
        {
            int a = math.max(0, i - 1), b = math.min(path.Count - 1, i + 1);
            float2 t = math.normalizesafe(path.Xz[b] - path.Xz[a], new float2(1f, 0f));
            float2 xz = path.Xz[i] + new float2(-t.y, t.x) * lateral;
            return new float3(xz.x, prof.Ground[i], xz.y);
        }

        private static void Add(GradeLines g, float3 a, float3 b, UnityEngine.Color c, float w)
        {
            g.Seg.Add(new Line3.Segment(a, b));
            g.Color.Add(c);
            g.Width.Add(w);
        }

        /// <summary>The pieces' grade overlay, queued for the draw job; none for a piece being dragged.</summary>
        private void DrawGrade(TrailOverlayQueue buffer, ref TerrainHeightData hd)
        {
            var projected = OverlayRenderSystem.StyleFlags.Projected;
            var round = new float2(1f, 1f);
            for (int i = 0; i < m_Book.Count; i++)
            {
                if (i == m_DragPiece || !(m_Book[i].Draw is GradeLines g))
                    continue;
                for (int k = 0; k < g.Seg.Count; k++)
                    buffer.DrawLine(g.Color[k], g.Color[k], 0f, projected, g.Seg[k], g.Width[k], round);
                m_LinesShapes += g.Seg.Count;
                GradeGuardKind guard = m_Book[i].Guard;
                if (guard != GradeGuardKind.None && guard != GradeGuardKind.OffMap && guard != GradeGuardKind.TooLarge)
                    buffer.DrawCircle(GuardColor, GuardColor, 0f, projected, new float2(0f, 1f), RunAreaEmit.Ground(ref hd, m_Book[i].GuardAt), 10f);
            }
        }

        /// <summary>The dev / bridge status of the mode.</summary>
        internal string GradeStatus()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"cat track {(CatTrackMode ? "on" : "off")}, ski way {(SkiWay ? "on" : "off")}, width {CatWidthM:F0} m, {m_Book.Count} graded piece(s): ");
            for (int i = 0; i < m_Book.Count; i++)
            {
                TrackPieceGrade e = m_Book[i];
                string state = e.NoGrading ? "no grading" : !e.Quick ? "new" : e.Checking ? "checking" : e.Ok ? "ok" : "refused";
                sb.Append(i == 0 ? "" : "; ").Append($"{i + 1} {state}");
                if (e.Prof != null)
                    sb.Append($" {e.Path.LengthM:F0} m max {e.Prof.MaxGradeAbs * 100f:F0} % feasible {e.Prof.Feasible} guard {e.Guard}");
            }
            sb.Append($"; solves quick {GradeQuickSolves} full {GradeFullSolves}, jobs dropped {m_Book.Dropped} canceled {m_Book.Canceled}, job {(m_GradeTask != null ? "out" : "none")}");
            return sb.ToString();
        }
    }
}
