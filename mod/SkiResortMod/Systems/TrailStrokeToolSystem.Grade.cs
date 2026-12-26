// The trail tool's Cat track mode (partial): strokes become pending cat tracks (TrailCatTrack, two-way, one width, hard corners kept).
//   * Preview: each piece solves its grade (CatTrackGrade.cs). The quick solve runs on the piece's revision. The full solve runs
//     later on a worker. A newer piece, a built trail, a terrain epoch, a mode switch, Cancel, a close or a load drops it (TrackSolveBook).
//   * Overlay through the draw job's queue. This file only reads heights.
//   * Create: every piece fully solved now. A piece infeasible or guarded refuses, and nothing is queued. Else ONE request in join order:
//     TrailSystem.TrackEarth.cs grades and builds them in one PostTool apply. Pieces not built stay pending (CatCreateReported).
// Logs: "Trail tool [grade]" per mode change, solve and refusal. One "[cost]" line per full solve.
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
            new UnityEngine.Color(1.0f, 0.75f, 0.15f, 0.9f),    // up to 5 points over, and a climb on foot (wider)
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
        /// <summary>The dock's Dig only check, code name Ski way (narrow, cut only). Off at each load.</summary>
        internal bool SkiWay { get; private set; }
        private readonly WheelWidth m_Wheel = new WheelWidth();
        /// <summary>Dig only's own width (8-12 m, 10 at the start and after a load).</summary>
        private readonly WheelWidth m_DigWheel = new WheelWidth(GradeParams.NarrowMinTopWidthM, GradeParams.NarrowMaxTopWidthM, GradeParams.NarrowTopWidthM);
        private WheelWidth WheelNow => SkiWay ? m_DigWheel : m_Wheel;
        /// <summary>The Options width the wheel was last reset to (NaN after a load).</summary>
        private float m_WheelOption = float.NaN;
        /// <summary>The brush width of the profile in use (8-32 m, Dig only 8-12 m; each Ctrl + wheel tick).</summary>
        internal float CatWidthM => WheelNow.Shown;
        /// <summary>The one width of every piece: the profile's in use, once its wheel has rested.</summary>
        private float CatPieceWidthM => WheelNow.Applied;
        /// <summary>The kind and flags Create builds: the dock's, or a two-way cat track with the dock's lights and signs.</summary>
        internal byte BuildKind => CatTrackMode ? TrailRules.TrailCatTrack : Kind;
        internal int BuildFlags => CatTrackMode ? TrailRules.FlagTwoWay | (Flags & (TrailRules.FlagLights | TrailRules.FlagSignsOff)) : Flags;

        private readonly TrackSolveBook m_Book = new TrackSolveBook();
        private GradeParams m_BookParams;
        private int m_BookRevision = -1;
        private long m_BookWorld = long.MinValue;
        private int m_CatSeq = -1, m_CatWait;          // a graded create in flight: its sequence, the updates waited
        private List<TrailShape> m_CatSent;             // its pending pieces, in join order
        /// <summary>A graded create waits for its report: the pending pieces take no edit (input, width, Dig only) until then.</summary>
        internal bool CatCreateInFlight => m_CatSeq >= 0;
        /// <summary>Its report stands: TrailSystem applied the request at the PostTool of the last frame.</summary>
        private bool CatReportIsIn => CatCreateInFlight && m_Trails.LastCatTracks.Seq == m_CatSeq;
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

        /// <summary>Trail <-> Cat track: the pending pieces and their undo steps stay. Into Cat track they take the one width and their hard
        /// corners (CatTrackModeRules.ToCatTrack) and start their solves. Into Trail their solves are canceled and they stay as they are.</summary>
        private void SetCatTrackMode(bool on, string source)
        {
            if (CatTrackMode == on)
                return;
            BuildReleasedNow("mode switch");
            Closed(true);
            GradeBookClear();   // every solve canceled; a create in flight still gets its report (CatCreateReported)
            CatTrackMode = on;
            int changed = 0;
            if (on)
            {
                // a Ctrl + wheel width stays across mode switches; a load or a new Options width starts from the Options value
                float option = Mod.Settings?.CatTrackWidthM ?? GradeParams.DefaultTopWidthM;
                if (option != m_WheelOption)
                {
                    m_Wheel.Reset(option);
                    m_WheelOption = option;
                }
                // in flight, the report matches the sent pieces by object: they are not replaced before it (OneWidth follows after it)
                if (!CatCreateInFlight)
                    changed = m_Pending.Retype(s => CatTrackModeRules.ToCatTrack(s, CatPieceWidthM));
            }
            if (m_Pending.Count > 0)
                Mod.Log.Info($"{Tag} [pending] mode switch keeps {m_Pending.Count} piece(s) and {m_Pending.UndoDepth} undo step(s)" +
                             (on ? $", {changed} shape(s) set to the cat track width and corners" : ", their solves canceled"));
            Mod.Log.Info($"{Tag} [mode] {(on ? $"cat track, {CatWidthM:F0} m{(SkiWay ? ", dig only" : "")}; {GradeParamsNow().Describe()}" : "trail")} ({source})");
        }

        /// <summary>Dig only (the dock's check): the pieces take its width and re-solve with its params.</summary>
        internal string SetSkiWay(bool on, string source)
        {
            if (SkiWay != on)
            {
                SkiWay = on;
                Mod.Log.Info($"{Tag} [grade] dig only {(on ? "on" : "off")}: {GradeParamsNow().Describe()} ({source})");
            }
            return "ski way " + (on ? "on" : "off");
        }

        /// <summary>Ctrl + wheel in Cat track mode: the brush within the profile's range now, the pieces once the wheel rests. Each profile
        /// keeps its own width.</summary>
        private void CatWheel(float factor) => WheelNow.Spin(factor);

        private System.Func<int, TrailShape> m_Priced;

        /// <summary>The shape pending piece <paramref name="i"/> is priced on: in Cat track mode the graded center line Create builds,
        /// once the piece has its quick solve (CatTrackModeRules.PricedShape); else the piece.</summary>
        private TrailShape PricedPiece(int i) =>
            CatTrackMode && i < m_Book.Count ? CatTrackModeRules.PricedShape(m_Pending[i], m_Book[i]) : m_Pending[i];

        /// <summary>PricedPiece for TrailPending.Blocker in Cat track mode, null in Trail mode (each piece priced as it is).</summary>
        private System.Func<int, TrailShape> PricedFn => CatTrackMode ? m_Priced = m_Priced ?? PricedPiece : null;

        /// <summary>The settings' grade knobs (Options are in degrees; 14 = 25 %), at the width of the profile in use.</summary>
        private GradeParams GradeParamsNow()
        {
            GradeParams p = TrailSystem.TrackSettings();
            if (SkiWay)
                return GradeParams.SkiWay(p, CatPieceWidthM);
            p.TopWidthM = CatPieceWidthM;
            return p;
        }

        /// <summary>The stroke's shape: hard corners kept in Cat track mode, the trail's smoothing otherwise.</summary>
        private TrailShape SmoothStroke(List<float3> raw) => CatTrackMode ? CatTrackModeRules.SmoothCornered(raw) : TrailRules.Smooth(raw);

        /// <summary>Every solve dropped and the job in flight canceled (DropPending: Create, Cancel, a close, a mode switch, a load).</summary>
        private void GradeClosed()
        {
            GradeBookClear();
            m_CatSeq = -1;   // a create in flight reports to nobody: its pieces were dropped
            m_CatSent = null;
        }

        /// <summary>Every solve dropped and the job in flight canceled; the pieces stay (a switch to Trail mode).</summary>
        private void GradeBookClear()
        {
            m_Book.Clear();
            m_BookRevision = -1;
            m_BookWorld = long.MinValue;
            m_BookParams = null;
        }

        // ------------------------------------------------------------------------------------------------------------ the solve

        /// <summary>Every update in Cat track mode: one width, the book follows the pieces and the params (a new entry: its quick solve), a
        /// finished job is taken, a due full solve starts.</summary>
        private void UpdateGrade()
        {
            PollGrade();
            CatCreateReported();
            if (!CatTrackMode || CatCreateInFlight)
                return;   // in flight: no width or solve change until the report (the built pieces are matched by object)
            m_Wheel.Tick();
            m_DigWheel.Tick();   // a spin right before the check switched still lands on its own profile
            m_Pending.OneWidth(CatPieceWidthM);
            GradeParams p = GradeParamsNow();
            // the world under the solves: a trail built or changed, a terrain epoch or a bought map tile re-solves every piece
            long world = CatTrackModeRules.WorldStamp(m_Trails.Version, m_Trails.TerrainKey, m_Trails.LandRevision);
            if (m_BookRevision != m_Pending.Revision || !CatTrackModeRules.SameParams(p, m_BookParams) || m_BookWorld != world)
            {
                m_BookRevision = m_Pending.Revision;
                m_BookParams = p;
                m_BookWorld = world;
                if (m_Book.Sync(m_Pending.Pieces, p, world))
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
            // the rect and the obstacles before the profile: in a crossed run and at a lot the profile is held to the ground
            bool haveRect = GradeRaster.Bounds(map, path, null, p, out int4 rect, out float reach);
            bool tooLarge = haveRect && GradeRaster.TooLarge(rect);
            GradeObstacles obs = haveRect && !tooLarge ? m_Trails.TrackObstacles(map, rect) : new GradeObstacles();
            GradeLots lots = GradeLots.Of(map, obs.Lots);
            // the centerline ground, or the lowest ground across Dig only's top: the full solve takes the same array
            float[] ground = GradeInput.SolveGround(path, p, xz => TerrainUtils.SampleHeight(ref hd, new float3(xz.x, 0f, xz.y)), lots);
            e.Path = path;
            e.Prof = haveRect && !tooLarge ? GradeSolver.QuickProfile(path, ground, p, obs.Runs, lots) : GradeProfile.Solve(path, ground, p);
            GradeQuickSolves++;
            SetClimb(e, ground, obs.Runs, lots);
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
            e.DueTicks = ((SolveCtx)e.Ctx).EditTicks + (BuildOnRelease ? 0L : (long)(GradeDebounceMs * System.Diagnostics.Stopwatch.Frequency / 1000.0));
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
            SetClimb(e, c.Ground, c.Obstacles.Runs, GradeLots.Of(c.Map, c.Obstacles.Lots));
            BuildGradeLines(e);
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "{0} [grade] {1}: {2}; {3}; guard {4}{5}; outline {6}; {7}; [cost] main {8:F1} ms (quick {9:F1}, snapshot {10:F1}), solve {11:F1} ms " +
                "(raster {12:F1}, guards {13:F1}, outline {14:F1}), rect {15} x {16}{17}; edit to result {18:F0} ms{19}",
                Tag, mode + ClimbText(e.Path, e.Climb), res.Prof.Feasible ? "feasible" : $"INFEASIBLE (shortfall {res.Prof.ShortfallM:F0} m)",
                GradeInput.Describe(e.Path, res.Prof, res.Raster, e.Params), e.Guard,
                e.Guard != GradeGuardKind.None ? $" at ({e.GuardAt.x:F0}, {e.GuardAt.y:F0})" : string.Empty,
                e.Ring != null ? e.Ring.Length + " node(s)" : "none", res.Raster.Describe(), c.QuickMs + snapMs, c.QuickMs, snapMs, res.TotalMs,
                res.RasterMs, res.GuardMs, res.RingMs, c.Rect.z, c.Rect.w, res.Crossing ? $", crossed run(s), allowance {res.Allowance:F1} m" : string.Empty,
                SkiFrameCost.Ms(c.EditTicks), probe != null ? $"; snapshot vs engine height max {probe.ParityM:F3} m" : string.Empty));
            ReplayLine(e, c);
        }

        /// <summary>A refused solve as numbers (Diagnostics on): the drawn points, the ground under the track every 8 m, the lots and towers
        /// near it. A test host can solve it again from this line.</summary>
        private void ReplayLine(TrackPieceGrade e, SolveCtx c)
        {
            if (!SkiResortSettings.DiagnosticsOn || (e.Guard == GradeGuardKind.None && e.Prof.Feasible))
                return;
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append(Tag).Append(" [grade] replay: ").Append(e.Params.Describe()).Append("; need ")
              .Append((e.Prof.NeedGradeAbs * 100f).ToString("F1", inv)).Append(" %; points");
            foreach (float2 v in CatTrackModeRules.PathPoints(e.Shape))
                sb.Append(' ').Append(v.x.ToString("F1", inv)).Append(',').Append(v.y.ToString("F1", inv));
            sb.Append("; ground every 4 samples of ").Append(e.Path.StepM.ToString("F3", inv)).Append(" m");
            for (int i = 0; i < e.Path.Count; i += 4)
                sb.Append(' ').Append(c.Ground[i].ToString("F1", inv));
            sb.Append("; lots (center, right, half, window)");
            int far = 0;
            foreach (GradeObstacles.Lot l in c.Obstacles.Lots)
            {
                if (e.Path.Nearest(l.Center, out float _, out int _) > c.Reach + math.length(l.Half))
                {
                    far++;
                    continue;
                }
                sb.AppendFormat(inv, " [{0:F1},{1:F1} {2:F3},{3:F3} {4:F0}x{5:F0} {6:F1},{7:F1},{8:F1},{9:F1} {10}{11} y{12:F1}]", l.Center.x, l.Center.y,
                    l.Right.x, l.Right.y, l.Half.x, l.Half.y, l.WinMin.x, l.WinMin.y, l.WinMax.x, l.WinMax.y, l.Cuts ? "cut" : "-", l.Fills ? "fill" : "-", l.PlaneY);
            }
            sb.Append(", ").Append(far).Append(" farther; towers");
            foreach (GradeObstacles.Tower t in c.Obstacles.Towers)
                sb.AppendFormat(inv, " {0:F1},{1:F1}", t.At.x, t.At.y);
            Mod.Log.Info(sb.ToString());
        }

        // ------------------------------------------------------------------------------------------------------------ climbs on foot

        /// <summary>The climb on foot of a solved piece (TrackClimbRules, on the graded heights) and its warning.</summary>
        private void SetClimb(TrackPieceGrade e, float[] ground, List<float2[]> runs, GradeLots lots)
        {
            ClimbHelp help = m_Trails.ClimbHelpNow();
            e.Climb = TrackClimbRules.WithoutLifts(TrackClimbRules.Of(e.Path, e.Prof), e.Path, e.Prof.Y, help.Lifts);
            e.ClimbMsg = TrackClimbRules.Msg(e.Path, e.Prof, e.PlanParams ?? e.Params, e.Climb, help, p => GradeSolver.QuickProfile(e.Path, ground, p, runs, lots));
        }

        /// <summary>The same for the readout, at its cadence: a trail on the ground as it is, a cat track on the profile alone (no lot or
        /// crossed run).</summary>
        private void ClimbOf(Live live, System.Func<float2, float> height)
        {
            GradeParams p = GradeParamsNow();
            GradePath path = GradePath.Build(CatTrackModeRules.PathPoints(live.Shape), p.SampleStepM);
            if (path == null)
                return;
            live.ClimbPathM = path.LengthM;
            ClimbHelp help = m_Trails.ClimbHelpNow();
            if (!CatTrackMode)
            {
                live.Climb = TrackClimbRules.OnGround(path, height, TrackClimbRules.SpeedCap(false), help.Lifts, out float[] y);
                live.ClimbMsg = TrackClimbRules.Msg(live.Climb, path, y, help);
                return;
            }
            GradeProfile prof = GradeProfile.Solve(path, GradeInput.SolveGround(path, p, height), p);
            live.Climb = TrackClimbRules.WithoutLifts(TrackClimbRules.Of(path, prof), path, prof.Y, help.Lifts);
            live.ClimbMsg = TrackClimbRules.Msg(path, prof, p, live.Climb, help);
        }

        private static string ClimbText(GradePath path, TrackClimb c)
        {
            if (c == null || !c.Warn)
                return string.Empty;
            TrackClimb.Stretch s = c.Stretches[c.Worst];
            float2 at = c.SpotOn(path);
            return string.Format(CultureInfo.InvariantCulture, ", CLIMB {0:F1} m on foot in {1} stretch(es), the longest {2:F1} m from {3:F0} to {4:F0} m at ({5:F0}, {6:F0})",
                c.ClimbM, c.Stretches.Count, s.ClimbM, s.FromM, s.ToM, at.x, at.y);
        }

        /// <summary>The climbs of the readout's shape: the steepest window's bar in the warning color.</summary>
        private static void DrawClimb(TrailOverlayQueue buffer, ref TerrainHeightData hd, Live live)
        {
            if (!live.Climb.Warn || live.Shape == null || live.Shape.Count < 2 || !(live.ClimbPathM > 0f))
                return;
            float[] arc = TrailRules.Arc(live.Shape.Pos);
            float k = arc[arc.Length - 1] / live.ClimbPathM;   // the grade path is a curve through the shape's points
            foreach (TrackClimb.Stretch s in live.Climb.Stretches)
                DrawBar(buffer, ref hd, live.Shape, arc, s.FromM * k, s.ToM * k, GradeColors[1]);
        }

        // ------------------------------------------------------------------------------------------------------------ create

        /// <summary>CreatePending in Cat track mode (the book synced, the trail rules and the money passed on the priced shapes,
        /// <paramref name="fee"/> = the total): every
        /// piece fully solved, any piece infeasible or guarded refuses with its reason (nothing queued); else one graded create.</summary>
        private string CreateCatTracks(int fee, string source)
        {
            if (m_CatSeq >= 0)
                return "busy: a create is in flight";
            int n = m_Pending.Count;
            for (int i = 0; i < n; i++)
            {
                TrackPieceGrade e = m_Book[i];
                FinishGradeNow(e);
                GradeMsg why = e.NoGrading || e.Prof == null ? GradeMsg.Of("NO_GRADING")
                    : e.Guard != GradeGuardKind.None ? GradeGuards.Reason(e.Guard)
                    : !e.Prof.Feasible ? GradeInput.SteepMsg(e.Prof, e.PlanParams ?? e.Params)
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
            var sent = new List<TrailShape>(n);
            foreach (int i in order)
            {
                TrackPieceGrade e = m_Book[i];
                GradeParams pp = e.PlanParams ?? e.Params;
                // the built trail follows the graded center line, so the bench and the trail agree at a hard corner (DESIGN 3.A.3);
                // the same cached shape the dock fee priced (PricedPiece), so the charge is the fee shown
                TrailShape built = CatTrackModeRules.BuiltShape(e) ?? m_Pending[i];
                pieces.Add(new TrailSystem.TrackPiece { Shape = built, Path = e.Path, Prof = e.Prof, Params = pp, Joins = JoinsOfPiece(i), Climb = e.ClimbMsg });
                sent.Add(m_Pending[i]);
            }
            m_CatSeq = m_Trails.RequestCatTracks(pieces, $"stroke {Strokes} ({source})");
            m_CatSent = sent;
            m_CatWait = 0;
            PendingCreated++;
            Mod.Log.Info($"{Tag} [pending] create: {n} cat track piece(s), join order {string.Join(" ", order)}, fee {fee}, {PendingJoins.Count} loose end(s) " +
                         $"of built trails join it; graded at the next PostTool, the pieces stay until it reports ({source})");
            return $"creating {n} cat track piece(s), fee {fee}";
        }

        /// <summary>The report of the graded create in flight: every piece built drops the pending trail. Else the pieces not built stay
        /// (a refusal before the first write keeps all of them) and the refused or failed piece gets the focus.</summary>
        private void CatCreateReported()
        {
            if (m_CatSeq < 0)
                return;
            CatTracksResult r = m_Trails.LastCatTracks;
            if (r.Seq != m_CatSeq)
            {
                if (++m_CatWait > 120)   // the request never ran (TrailSystem off): keep every piece
                {
                    Mod.Log.Warn($"{Tag} [pending] create {m_CatSeq} got no report in 120 updates: the pieces stay pending");
                    m_CatSeq = -1;
                    m_CatSent = null;
                    if (BuildOnRelease)
                        DropPending();   // no second try on its own
                }
                return;
            }
            List<TrailShape> sent = m_CatSent;
            m_CatSeq = -1;
            m_CatSent = null;
            int n = sent?.Count ?? 0;
            if (CatTrackModeRules.AfterCreate(m_Pending, sent, r, out int focus))
            {
                Mod.Log.Info($"{Tag} [pending] create reported: {r.Built}/{n} piece(s) built");
                DropPending();
                return;
            }
            if (BuildOnRelease)
            {
                Mod.Log.Info($"{Tag} [pending] create reported: {r.Built}/{n} piece(s) built, the rest is dropped");
                DropPending();   // the stroke that failed goes, its reason stands at the cursor
                return;
            }
            m_FocusPiece = focus;
            HoverPiece = -1;
            m_DragPiece = -1;
            Mod.Log.Info($"{Tag} [pending] create reported: {r.Built}/{n} piece(s) built, {m_Pending.Count} kept pending" +
                         (r.Failed >= 0 ? $", the focus on refused piece {r.Failed + 1} (join order)" : ""));
        }

        // ------------------------------------------------------------------------------------------------------------ overlay

        /// <summary>A piece's overlay: the grade class along the centerline in runs of 4 samples, wider and in the warning color where skiers
        /// climb on foot, a cut or fill tick on both edges every 3 samples (length = the depth times its slope run).</summary>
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
                bool climb = e.Climb.Warn && e.Climb.Covers((i + j) / 2);
                for (int k = i; k < j; k++)
                    cls = math.max(cls, GradeProfile.GradeClass(math.abs(prof.SegGrade[k]), p.MaxGrade));
                Add(g, P(path, prof, i, 0f), P(path, prof, j, 0f), GradeColors[climb ? math.max(cls, 1) : cls], climb ? 6f : 3f);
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
            sb.Append($"cat track {(CatTrackMode ? "on" : "off")}, dig only {(SkiWay ? "on" : "off")}, width {CatWidthM:F0} m, {m_Book.Count} graded piece(s): ");
            for (int i = 0; i < m_Book.Count; i++)
            {
                TrackPieceGrade e = m_Book[i];
                string state = e.NoGrading ? "no grading" : !e.Quick ? "new" : e.Checking ? "checking" : e.Ok ? "ok" : "refused";
                sb.Append(i == 0 ? "" : "; ").Append($"{i + 1} {state}");
                if (e.Prof != null)
                    sb.Append($" {e.Path.LengthM:F0} m max {e.Prof.MaxGradeAbs * 100f:F0} % feasible {e.Prof.Feasible} guard {e.Guard}{ClimbText(e.Path, e.Climb)}");
            }
            sb.Append($"; solves quick {GradeQuickSolves} full {GradeFullSolves}, jobs dropped {m_Book.Dropped} canceled {m_Book.Canceled}, job {(m_GradeTask != null ? "out" : "none")}");
            return sb.ToString();
        }
    }
}
