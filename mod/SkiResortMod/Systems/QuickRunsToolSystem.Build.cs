// Quick runs tool: the build. Enter refuses a stale plan (re-scan) and a batch the city cannot pay. Otherwise BuildTrails
// (QuickRunsToolSystem.Trails.cs) builds the enabled runs as spine trails, TrailChunkRuns per frame. Right click (or the hub's Stop) stops at
// the next chunk boundary. What is built stays one undoable batch. Closing the tool keeps what is built. The hub's Undo deletes the batch
// through TrailSystem, which pays back each trail's m_Paid. A bind line follows each build.
// Probes ([probe], Measurement diagnostics only): the scan (plan hash, stage costs, snapshot parity) and the build chunks.
// Engine notes: EngineNotes/QuickRunsToolSystem.md (Build, Undo and refund, Probes)

using System.Collections.Generic;
using System.Globalization;
using Game.Common;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class QuickRunsToolSystem
    {
        private const int ScanAfterUndoFrames = 2;  // margin only: the scan's area query already skips the runs the Undo marked Deleted
        private int m_ScanAfterUndoFrame = -1;     // the frame of the scan after an Undo, -1 = none
        private const int BindCheckFrames = 150;    // the bind line: ownership binds new runs within its sweep (64 frames) + margin
        private struct BatchRun
        {
            public Entity Run;
            public int Id, Fee;
            public List<TrailSystem.FelledTree> Felled;   // the trees this trail's build felled: Undo stands them up again
        }

        private readonly List<int> m_EmitIdx = new List<int>();            // result indices of this emission
        private readonly List<BatchRun> m_Batch = new List<BatchRun>();
        private readonly List<BatchRun> m_BindCheck = new List<BatchRun>();
        private readonly List<int> m_BuildQueue = new List<int>();          // result indices not emitted yet
        private int m_EmitFrame, m_BindCheckFrame = -1, m_BuildTotal, m_BuildDone, m_BuildChunk, m_ChunkFrame, m_BuildTracks, m_ChunkMaxFrames;
        private double m_ChunkMaxMs;
        private int m_BuildStartFrame;
        private bool m_BatchFresh, m_BuildNextFrame, m_StopBuild, m_BuildPartial;
        private long m_BuildFee, m_BuildStartTicks, m_ChunkStartTicks;
        private string m_EmitWhy = "retry";

        /// <summary>Runs built so far / runs in this build (the hub's and the tooltip's "Building runs N / M").</summary>
        internal int BuildDone => m_BuildDone;
        internal int BuildTotal => m_BuildTotal;
        internal bool Building => m_Phase == ToolPhase.Emitted || m_Phase == ToolPhase.Retry;

        /// <summary>A scan, a plan or a build is on. False: only the outline of the region.</summary>
        internal bool PlanOnGround => m_Phase != ToolPhase.Region;

        /// <summary>Enter / the hub's Build: refuse, or emit every enabled candidate.</summary>
        private void BuildFromTool(string why)
        {
            if (m_Phase != ToolPhase.Preview || m_Published.Status != AutoPlanStatus.Ok)
            {
                Say($"QuickRuns [build]: nothing to build ({why}) — scan a region first", NoticeKey("NEED_SCAN"));
                return;
            }
            if (m_TreesOn)
            {
                // Tree definitions and run definitions never share a frame: clear the tree preview, build next frame
                SetTrees(false, "build");
                m_BuildNextFrame = true;
                return;
            }
            if (!WorldUnchanged(out string changed))
            {
                Say($"QuickRuns [build]: the world changed since the scan ({changed}) — scanning again ({why})", NoticeKey("RESCANNED"));
                BeginScan("world changed");
                return;
            }
            RefreshEnabled();
            if (m_Totals.Enabled == 0)
            {
                Say($"QuickRuns [build]: every run is left out ({why})", NoticeKey("NOTHING_ENABLED"));
                return;
            }
            long money = CityMoney();
            long lifts = LiftCostOn();   // plan 3.3: the city must pay the runs and the lifts switched on before anything is built
            if (!QuickRunsRules.CanPay(money, m_Totals.Fee + lifts))
            {
                Say($"QuickRuns [build]: REFUSED — the batch costs {m_Totals.Fee} (runs) + {lifts} (lifts), the city has {money} ({why})",
                    QuickRunsRules.TipPrefix + "WARN[" + QuickToolWarning.MoneyShort + "]");
                return;
            }
            BuildTrails(why);   // spine trails (QuickRunsToolSystem.Trails.cs)
        }

        /// <summary>Move the next chunk off the queue into m_EmitIdx (the caller emits it now, or next frame through phase Retry).</summary>
        private void TakeChunk()
        {
            m_EmitIdx.Clear();
            while (m_EmitIdx.Count < TrailChunkRuns && m_BuildQueue.Count > 0)
            {
                m_EmitIdx.Add(m_BuildQueue[0]);
                m_BuildQueue.RemoveAt(0);
            }
            m_BuildChunk++;
            m_ChunkStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            m_ChunkFrame = m_Frame;
            m_EmitWhy = $"chunk {m_BuildChunk}";
        }

        /// <summary>Right click or the hub's Stop while building: the chunk in flight finishes, nothing after it is emitted.</summary>
        private void RequestStopBuild(string why)
        {
            if (!Building || m_StopBuild)
                return;
            m_StopBuild = true;
            Say($"QuickRuns [build]: stop requested ({why}) — the chunk in flight finishes, {m_BuildQueue.Count} run(s) will not be built");
            Bump();
        }

        /// <summary>The build ends (done, stopped, or a later chunk refused): the batch, the bind line, the preview gone.</summary>
        private void FinishBuild()
        {
            m_BindCheck.Clear();
            m_BindCheck.AddRange(m_Batch);
            m_BindCheckFrame = m_Frame + BindCheckFrames;
            m_BatchFresh = m_Batch.Count > 0;
            int notBuilt = m_BuildTotal - m_BuildDone;
            bool stopped = m_StopBuild && notBuilt > 0;
            m_BuildQueue.Clear();
            m_Refused.Clear();
            m_Phase = ToolPhase.Region;
            DropPreview(null);
            LastBuildText = $"{m_Batch.Count} of {m_BuildTotal} run(s) in {m_BuildChunk} chunk(s)" +
                            $"{(stopped ? ", stopped" : m_BuildPartial ? ", partly refused" : string.Empty)}";
            string wall = string.Format(CultureInfo.InvariantCulture, "{0:F0} ms wall", SkiFrameCost.Ms(m_BuildStartTicks));
            string notice = stopped ? NoticeKey("STOPPED") : m_BuildPartial ? NoticeKey("PARTIAL") : NoticeKey("BUILT");
            if (m_BuildPartial && !stopped)
                notice = NoticeKey("PARTIAL_TRAILS");
            Say($"QuickRuns [build]: {(stopped ? "STOPPED" : m_BuildPartial ? "PARTLY BUILT" : "BUILT")} — {m_Batch.Count} of {m_BuildTotal} " +
                $"trail(s) in {m_BuildChunk} chunk(s), {wall}; {m_TrailRefused} refused (trail rules or money), {m_TrailMissing} without an answer, " +
                $"{m_TreesFelled} wild tree(s) felled inside them (they paid at create like drawn trails and link to the nearest Ski Area Welcome " +
                $"Sign; bind line in {BindCheckFrames} frames); the hub's Undo removes the batch with a refund (right click does not)", notice);
            if (SkiResortSettings.DiagnosticsOn && m_BuildChunk > 0)
                Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                    "QuickRuns [probe] build summary: {0} chunk(s) of {1}, {2} cat track(s) and {3} piste(s) queued, {4:F0} ms wall ({5:F0} ms and " +
                    "{6:F1} frame(s) per chunk on average), worst chunk {7:F0} ms wall, most frames {8}", m_BuildChunk, TrailChunkRuns, m_BuildTracks,
                    m_BuildTotal - m_BuildTracks, SkiFrameCost.Ms(m_BuildStartTicks), SkiFrameCost.Ms(m_BuildStartTicks) / m_BuildChunk,
                    (m_Frame - m_BuildStartFrame) / (double)m_BuildChunk, m_ChunkMaxMs, m_ChunkMaxFrames));
            m_StopBuild = m_BuildPartial = false;
            Bump();
            // The lifts do not follow on their own: the hub's "Build lifts" starts the queue (the strings say so). The queue makes the station
            // placer the active tool, which closes this tool and ends its Undo, so a chained start would take the Undo of every run build.
        }

        /// <summary>Every frame (QuickRunsHotkeySystem): the tool's frame counter while closed, and the bind line of the last batch.</summary>
        internal void TickWatch()
        {
            if (!IsActive)
                m_Frame++;
            if (m_Notice != null && Notice == null)
            {
                m_Notice = null;
                Bump();   // the notice expired: the hub drops it too
            }
            if (m_BindCheckFrame < 0 || m_Frame < m_BindCheckFrame)
                return;
            m_BindCheckFrame = -1;
            int bound = 0, paid = 0, gone = 0;
            long sum = 0;
            var gates = new HashSet<Entity>();
            foreach (BatchRun b in m_BindCheck)
            {
                if (!EntityManager.Exists(b.Run) || EntityManager.HasComponent<Deleted>(b.Run))
                {
                    gone++;
                    continue;
                }
                if (!TrailBind(b, out Entity trailGate, out int trailPaid))
                    continue;
                // A trail paid its fee at create (m_Paid); its binding only links the sign
                if (trailGate != Entity.Null)
                {
                    bound++;
                    gates.Add(trailGate);
                }
                paid++;
                sum += trailPaid;
            }
            Mod.Log.Info($"QuickRuns [bind]: {bound} of {m_BindCheck.Count} run(s) bound to {gates.Count} sign(s), {paid} paid, charged {sum} " +
                         $"(preview total {m_BuildFee}{(sum == m_BuildFee ? ", equal" : ", DIFFERENT: the area the bind measured differs from the plan's")})" +
                         $"{(gone > 0 ? $", {gone} already gone" : string.Empty)}");
            Bump();
        }

        /// <summary>Delete the batch: each trail through TrailSystem, which refunds its m_Paid when the queued delete applies.</summary>
        private void UndoBatch(string why)
        {
            if (m_Batch.Count == 0)
            {
                Say($"QuickRuns [undo]: nothing to undo ({why})", NoticeKey("NOTHING_TO_UNDO"));
                return;
            }
            long trailRefund = 0;
            var felled = new List<TrailSystem.FelledTree>();
            int deleted = 0, skipped = 0;
            foreach (BatchRun b in m_Batch)
            {
                if (UndoTrail(b, out int trailPaid))
                {
                    trailRefund += trailPaid;
                    felled.AddRange(b.Felled);
                    deleted++;
                }
                else
                    skipped++;   // deleted meanwhile: nothing comes back, as for a bulldozed trail
            }
            TrailSys.RequestStandTrees(felled, "planner undo");   // after the deletes, in the same queue
            int count = m_Batch.Count;
            m_Batch.Clear();
            m_BindCheck.Clear();
            m_BindCheckFrame = -1;
            m_BatchFresh = false;
            // The build dropped the plan (FinishBuild), so Build stayed gray after an Undo until the player scanned again.
            // The region is still there: scan it again on its own. The obstacles then match the scan before the build, so the
            // scan job's plan cache gives that plan back (realize only). The scan replaces the lift sheet, as a hand scan does.
            bool rescan = ScanAfterUndoPossible(out string noScan);
            if (rescan)
                m_ScanAfterUndoFrame = m_Frame + ScanAfterUndoFrames;
            Say($"QuickRuns [undo]: UNDONE ({why}) — {deleted} of {count} trail(s) deleted, {skipped} already gone; refund {trailRefund} by " +
                $"TrailSystem with the trail deletes, {felled.Count} felled tree(s) to stand again; " +
                (rescan ? $"the region is scanned again in {ScanAfterUndoFrames} frame(s)" : "no scan: " + noScan),
                NoticeKey(rescan ? "UNDONE_RESCAN" : "UNDONE"));
            Bump();
        }

        /// <summary>Whether an Undo can bring the plan back with a scan of the same region: corners closed, no tree filler (a scan turns it
        /// off), no build or tree cycle in flight. A scan in flight is restarted (it read the undone runs as obstacles).</summary>
        private bool ScanAfterUndoPossible(out string why)
        {
            why = !RegionClosed ? "the region is not closed"
                : m_TreesOn ? "the tree filler is on"
                : Building ? "a build runs"
                : m_Planting || RemovingTrees ? "trees are planted or removed"
                : m_Phase != ToolPhase.Region && m_Phase != ToolPhase.Preview && m_Phase != ToolPhase.Scanning ? "phase " + m_Phase
                : null;
            return why == null;
        }

        /// <summary>ScanAfterUndoFrames after the hub's Undo: scan the region again. The state is checked again (the player may have
        /// cleared the corners or turned the tree filler on in between).</summary>
        private void ScanAfterUndo()
        {
            m_ScanAfterUndoFrame = -1;
            if (!ScanAfterUndoPossible(out string why))
            {
                Say($"QuickRuns [undo]: no scan after the undo — {why}");
                return;
            }
            if (m_Phase == ToolPhase.Scanning)
                DropPreview(null);   // that scan read the undone runs as obstacles
            BeginScan("undo");
        }

        private void ClearBatch(string why)
        {
            m_Batch.Clear();
            m_BatchFresh = false;
            m_BuildNextFrame = false;
            m_BuildQueue.Clear();
            m_BuildTotal = m_BuildDone = 0;
            m_StopBuild = m_BuildPartial = false;
            m_EmitIdx.Clear();
            if (why == "load")
            {
                m_BindCheck.Clear();
                m_BindCheckFrame = -1;
            }
        }

        // ---------------------------------------------------------------- probes (Measurement diagnostics only)

        /// <summary>The scan's proof lines (the cross-runtime gate): the plan hash, the options and inputs prints, the planner's
        /// per-pass ms, the realizer's ms by stage, the total, the blocked cells, what the realizer kept. Then the snapshot parity (the
        /// planner's sampler vs TerrainUtils.SampleHeight at 64 points of the region).</summary>
        private void ProbeScan(QuickRunsScanJob job, double ms)
        {
            if (job != null)
            {
                RealizeReport rep = job.Report;
                QuickRunsScanJob.Planned p = job.Plan;
                Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                    "QuickRuns [probe] runs-first {0}: plan {1}, result {2:x16}, options {3:x16} (density {4}), inputs {5}; planner {6} ms " +
                    "[{7}]; blocked cells {8} of {9}; realizer {10:F0} ms (lattice {11:F0}, lifts {12:F0}, pistes {13:F0}, tracks {14:F0}, graph {15:F0}), " +
                    "checks {16:F0} ms, job {17:F0} ms, scan {18:F0} ms wall; kept piste km {19:F2} of {20:F2}, track km {21:F2} of {22:F2}, " +
                    "unserved {23}, lifts clear {24} of {25}, layers {26:F1} MB",
                    job.Id, p == null ? "none" : p.Hash.ToString("x16", CultureInfo.InvariantCulture) + (job.FromCache ? " (cached)" : string.Empty),
                    job.Result?.Fingerprint ?? 0UL, job.Options.Fingerprint(), m_Knobs.Density,
                    job.PlannerInputs == null ? "none (bare)" : job.PlannerInputs.Fingerprint().ToString("x16", CultureInfo.InvariantCulture),
                    p == null ? "-" : p.PlanMs.ToString("F0", CultureInfo.InvariantCulture), job.PassText(), p?.BlockedCells ?? 0,
                    p == null ? 0 : p.BlockedCells + p.OpenCells, job.RealizeMs, rep.LatticeMs, rep.LiftMs, rep.PisteMs, rep.TrackMs, rep.GraphMs,
                    job.PrecheckMs, job.TotalMs, ms, rep.PisteKmKept + rep.GradedKmKept, rep.PisteKmPlanned + rep.GradedKmPlanned, rep.TrackKmKept,
                    rep.TrackKmPlanned, rep.UnservedAreas, rep.LiftsClear, rep.Lifts, rep.LayerBytes / 1048576.0));
                // the cross-runtime prints: rf-replay on a dump of this scan names the first pass that differs from the host
                Mod.Log.Info($"QuickRuns [probe] runs-first prints {job.Id}: plan {(p == null ? "none" : p.Hash.ToString("x16", CultureInfo.InvariantCulture))}; {job.PrintsText()}");
            }
            TerrainHeightData hd = m_TerrainSystem.GetHeightData();
            float worst = 0f;
            int n = 0;
            if (hd.isCreated && m_Snap != null)
            {
                Colossal.Mathematics.Bounds2 b = SnapBounds();
                float2 size = b.max - b.min;
                for (int j = 1; j <= 8; j++)
                {
                    for (int i = 1; i <= 8; i++)
                    {
                        var pt = new float3(b.min.x + size.x * i / 9f, 0f, b.min.y + size.y * j / 9f);
                        float a = m_Snap.Sample(pt), g = TerrainUtils.SampleHeight(ref hd, pt);
                        if (!math.isfinite(a))
                            continue;
                        worst = math.max(worst, math.abs(a - g));
                        n++;
                    }
                }
            }
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "QuickRuns [probe] scan: snapshot parity max |snapshot - SampleHeight| {0:G3} m over {1} point(s) (0 expected: same float ops); " +
                "{2:F0} ms wall over {3} frame(s) (Mono)", worst, n, ms, m_ScanFrames));
        }

    }
}
