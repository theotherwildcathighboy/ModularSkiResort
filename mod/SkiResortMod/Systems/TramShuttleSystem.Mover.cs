// How TramShuttleSystem writes its cabins without stopping the main thread, and the [cost] lines that prove it.
//   * Poses: the main thread computes them (PlaceOnPath, PlaceSplitOnPath: unchanged math) and queues them. One small Burst job per
//     moving pass writes the Transforms on Dependency. EntityManager.SetComponentData<Transform> waited every frame for every job of
//     the city that reads or writes a Transform (EntityDataAccess.SetComponentData, CompleteReadAndWriteDependency, 1.7.0f1).
//   * Tags: the Updated bounds tags and the InterpolatedTransform enrollments are ModificationBarrier4B commands (this Modification4B's
//     end, the same frame, before their readers in Modification5 and PreCulling), like ChairPinSystem's. A direct AddComponent waited
//     for every job in flight (EntityDataAccess.BeforeStructuralChange).
//   * Rare writes (a parked cabin, Park / ParkCarriage) stay direct: they happen at a rebuild or a gate change, not per frame.
// Timing: Modification4B. The next update completes this job first (CompletePoses), before any main-thread read of a cabin.
// Engine notes: EngineNotes/TramShuttleSystem.md ("Writes and waits")

using System.Diagnostics;
using Game.Common;
using Game.Objects;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TramShuttleSystem
    {
        private struct CabinPose
        {
            public Entity Target;
            public float3 Position;
            public quaternion Rotation;
            public byte Carriage;   // 1 = a carriage (counted apart from the cabins)
        }

        /// <summary>Writes the queued poses (distinct entities, checked alive when queued; no structural change can run before the job is
        /// complete). The idempotence is LiftLoopSampler.Write, the same test as the direct Write.</summary>
        [BurstCompile]
        private struct WriteCabinPosesJob : IJob
        {
            [ReadOnly] public NativeArray<CabinPose> Poses;
            public ComponentLookup<Transform> Transforms;
            public NativeArray<int> Counts;   // cabins moved, cabins in place, carriages moved, 1 = ran as Burst code

            public void Execute()
            {
                int moved = 0, inPlace = 0, carriages = 0;
                for (int i = 0; i < Poses.Length; i++)
                {
                    CabinPose pose = Poses[i];
                    if (!Transforms.TryGetComponent(pose.Target, out Transform transform))
                        continue;
                    bool wrote = LiftLoopSampler.Write(pose.Position, pose.Rotation, ref transform) == LiftLoopSampler.Moved;
                    if (wrote)
                        Transforms[pose.Target] = transform;
                    if (pose.Carriage != 0)
                        carriages += wrote ? 1 : 0;
                    else if (wrote)
                        moved++;
                    else
                        inPlace++;
                }
                Counts[0] = moved;
                Counts[1] = inPlace;
                Counts[2] = carriages;
                Counts[3] = 1;
                MarkManaged(Counts);
            }

            [BurstDiscard]
            private static void MarkManaged(NativeArray<int> counts)
            {
                counts[3] = 0;   // discarded by Burst: only managed code clears the flag
            }
        }

        private NativeList<CabinPose> m_Poses;
        private NativeArray<int> m_PoseCounts;
        private ComponentLookup<Transform> m_PoseTransforms;
        private JobHandle m_PoseHandle;
        private bool m_PosesScheduled;
        private int m_JobMoved, m_JobInPlace;   // the last completed job's cabins (0 when the last update scheduled none)

        // This update's ModificationBarrier4B buffer (ChairPinSystem.TagBuffer's pattern): a buffer lives for one Modification4B only.
        private ModificationBarrier4B m_TagBarrier;
        private EntityCommandBuffer m_TagBuffer;
        private bool m_TagBufferMade;

        private EntityCommandBuffer TagBuffer()
        {
            if (!m_TagBufferMade)
            {
                m_TagBuffer = m_TagBarrier.CreateCommandBuffer();
                m_TagBufferMade = true;
            }
            return m_TagBuffer;
        }

        private void MoverOnCreate()
        {
            m_TagBarrier = World.GetOrCreateSystemManaged<ModificationBarrier4B>();
            m_PoseTransforms = GetComponentLookup<Transform>(isReadOnly: false);
            m_Poses = new NativeList<CabinPose>(8, Allocator.Persistent);
            m_PoseCounts = new NativeArray<int>(4, Allocator.Persistent);
        }

        private void MoverOnDestroy()
        {
            m_PoseHandle.Complete();
            m_PosesScheduled = false;
            if (m_Poses.IsCreated)
                m_Poses.Dispose();
            if (m_PoseCounts.IsCreated)
                m_PoseCounts.Dispose();
        }

        /// <summary>Per load.</summary>
        private void MoverReset()
        {
            CompletePoses();
            m_JobMoved = m_JobInPlace = 0;
            m_Cost.Reset();
            m_CostRing.Reset();
            m_CostLines = 0;
            m_ProbePass = 0;
            ResetCostWindow();
        }

        /// <summary>The top of every update: the last pose job is complete (it ended frames ago: every reader of a Transform since waited
        /// for it), its counts are taken and the queue is empty.</summary>
        private void CompletePoses()
        {
            m_TagBufferMade = false;
            m_PassTraveling = false;
            m_PassTags = 0;
            m_ProbeTicks = 0;
            m_JobMoved = m_JobInPlace = 0;
            if (m_PosesScheduled)
            {
                m_PosesScheduled = false;
                m_PoseHandle.Complete();
                m_JobMoved = m_PoseCounts[0];
                m_JobInPlace = m_PoseCounts[1];
                m_DiagCarriageWrites += m_PoseCounts[2];
            }
            m_Poses.Clear();
        }

        /// <summary>The cabin can take a pose now (no wait: component presence only).</summary>
        private bool Posable(Entity e) =>
            EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e) && EntityManager.HasComponent<Transform>(e);

        private void QueuePose(Entity e, float3 position, quaternion rotation, bool carriage)
        {
            m_Poses.Add(new CabinPose { Target = e, Position = position, Rotation = rotation, Carriage = (byte)(carriage ? 1 : 0) });
        }

        /// <summary>The end of MovePass: the queued poses go to one job on Dependency.</summary>
        private void SchedulePoses()
        {
            if (m_Poses.Length == 0)
                return;
            m_PoseTransforms.Update(this);
            m_PoseHandle = new WriteCabinPosesJob
            {
                Poses = m_Poses.AsArray(),
                Transforms = m_PoseTransforms,
                Counts = m_PoseCounts,
            }.Schedule(Dependency);
            Dependency = m_PoseHandle;
            m_PosesScheduled = true;
        }

        // ------------------------------------------------------------ [cost]

        private const int SecTriggers = 0, SecRebuild = 1, SecPower = 2, SecWind = 3, SecPose = 4, SecTags = 5, SecProbe = 6, SecSchedule = 7;
        private const int CostPasses = 600;         // traveling passes per "[cost] mover" window
        private const int CostLinesPerLoad = 20;    // Diagnostics on: a line per window, up to this many. Off: the first window only
        private const int ProbeEvery = 32;          // Diagnostics on: every 32nd traveling pass times the waits the old write path had

        private readonly SkiFrameCost m_Cost = new SkiFrameCost("TramShuttle", "triggers", "rebuild", "power", "wind", "pose", "tags", "probe (diagnostics)", "schedule");
        private readonly SkiCostRing m_CostRing = new SkiCostRing(CostPasses);
        private int m_CostLines, m_CostTagPasses, m_CostTags;
        private double m_CostSum, m_CostWind, m_CostPose, m_CostTag, m_CostSchedule;
        private int m_PassTags;          // Updated tags this pass
        private bool m_PassTraveling;    // a cabin traveled this pass (a dwell writes nothing new and is not sampled)
        private int m_ProbePass, m_Probes;
        private long m_ProbeTicks;       // this update's probe, taken off the system's perf sample
        private double m_ProbeTransformSum, m_ProbeTransformMax, m_ProbeJobsSum, m_ProbeJobsMax;

        private void ResetCostWindow()
        {
            m_CostRing.Reset();
            m_CostTagPasses = m_CostTags = m_Probes = 0;
            m_CostSum = m_CostWind = m_CostPose = m_CostTag = m_CostSchedule = 0.0;
            m_ProbeTransformSum = m_ProbeTransformMax = m_ProbeJobsSum = m_ProbeJobsMax = 0.0;
        }

        /// <summary>Measurement diagnostics on, every ProbeEvery-th traveling pass: how long a direct Transform write, then a direct structural
        /// change, would wait here. Both are waits only (no change), so the probe is the old write path's cost at this point of the
        /// frame. Its time is not in the system's perf sample.</summary>
        private void ProbeOldWaits()
        {
            if (!m_PassTraveling || !SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn || ++m_ProbePass % ProbeEvery != 0)
                return;
            long t0 = Stopwatch.GetTimestamp();
            EntityManager.CompleteDependencyBeforeRW<Transform>();   // perf-sync-ok: the measurement itself, Diagnostics only, 1 in 32 passes
            long t1 = Stopwatch.GetTimestamp();
            EntityManager.CompleteAllTrackedJobs();                  // perf-sync-ok: the measurement itself, Diagnostics only, 1 in 32 passes
            long t2 = Stopwatch.GetTimestamp();
            double transform = SkiFrameCost.TicksMs(t1 - t0), jobs = SkiFrameCost.TicksMs(t2 - t1);
            m_Probes++;
            m_ProbeTransformSum += transform;
            m_ProbeTransformMax = math.max(m_ProbeTransformMax, transform);
            m_ProbeJobsSum += jobs;
            m_ProbeJobsMax = math.max(m_ProbeJobsMax, jobs);
            m_ProbeTicks = t2 - t0;
        }

        /// <summary>The end of a pass that traveled: one sample; the window's line when it is full.</summary>
        private void NotePassCost(double passMs)
        {
            if (!m_PassTraveling)
                return;
            m_CostRing.Add(passMs);
            m_CostSum += passMs;
            m_CostWind += m_Cost.FrameMs(SecWind);
            m_CostPose += m_Cost.FrameMs(SecPose);
            m_CostTag += m_Cost.FrameMs(SecTags);
            m_CostSchedule += m_Cost.FrameMs(SecSchedule);
            if (m_PassTags > 0)
            {
                m_CostTagPasses++;
                m_CostTags += m_PassTags;
            }
            int n = m_CostRing.Count;
            if (n < CostPasses)
                return;
            if (m_CostLines == 0 || (m_CostLines < CostLinesPerLoad && SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn))
            {
                m_CostLines++;
                m_CostRing.Percentiles(out double p50, out double p95, out double max);
                string probe = m_Probes == 0
                    ? "waits of a direct write: not probed (Options > Diagnostics off)"
                    : Inv($"waits of a direct write, {m_Probes} probe(s): Transform mean {m_ProbeTransformSum / m_Probes:F3} / max {m_ProbeTransformMax:F2} ms, ") +
                      Inv($"then every other job mean {m_ProbeJobsSum / m_Probes:F3} / max {m_ProbeJobsMax:F2} ms (not in the pass)");
                Mod.Log.Info(Inv($"TramShuttle [cost] mover, window {m_CostLines} of {n} traveling passes: main thread mean {m_CostSum / n:F3} / p50 {p50:F3} / ") +
                             Inv($"p95 {p95:F3} / max {max:F3} ms per pass (mean wind {m_CostWind / n:F3}, pose {m_CostPose / n:F3}, tags {m_CostTag / n:F3}, ") +
                             Inv($"schedule {m_CostSchedule / n:F3}); {m_CostTagPasses} tag pass(es), {m_CostTags} Updated tag(s) through ModificationBarrier4B; pose job {(m_PoseCounts[3] == 1 ? "Burst" : "managed")}; ") +
                             Inv($"section maxima since the load {m_Cost.MaximaText()}; ") + probe);
            }
            ResetCostWindow();
        }
    }
}
