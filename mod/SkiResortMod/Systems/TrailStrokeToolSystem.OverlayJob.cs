// The trail tool's overlay draw job (TrailOverlayBurst): its native arrays and the schedule.
// The built trails' thinned polylines (m_Flat, rebuilt in BuildDrawn on TrailOverlayRules.RedrawDue) are copied into NativeArrays once
// per rebuild; the main thread's other overlay calls of the frame are queued in m_Queue. One job per frame draws both in that order into
// the overlay buffer, on the buffer's dependency, and is handed back with AddBufferWriter (vanilla's pattern, AreaBorderRenderSystem.cs:
// 704-707, 1.7.0f1 :896-899). Nothing here allocates per frame: the arrays grow only when a rebuild needs more room.

using Game.Rendering;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailStrokeToolSystem
    {
        private readonly TrailOverlayFlat m_Flat = new TrailOverlayFlat();
        private NativeArray<float3> m_FlatPoints;
        private NativeArray<float4> m_FlatColors;
        private NativeArray<TrailOverlayRange> m_FlatRanges;
        private int m_FlatTrails;
        private NativeList<TrailOverlayCmd> m_Queue;
        private NativeArray<int> m_RanBurst;   // [0]: the last job ran as Burst code
        private JobHandle m_DrawJob;

        private void OverlayJobCreate()
        {
            m_FlatPoints = new NativeArray<float3>(1024, Allocator.Persistent);
            m_FlatColors = new NativeArray<float4>(1024, Allocator.Persistent);
            m_FlatRanges = new NativeArray<TrailOverlayRange>(16, Allocator.Persistent);
            m_Queue = new NativeList<TrailOverlayCmd>(1024, Allocator.Persistent);
            m_RanBurst = new NativeArray<int>(1, Allocator.Persistent);
        }

        private void OverlayJobDestroy()
        {
            m_DrawJob.Complete();
            if (m_FlatPoints.IsCreated)
                m_FlatPoints.Dispose();
            if (m_FlatColors.IsCreated)
                m_FlatColors.Dispose();
            if (m_FlatRanges.IsCreated)
                m_FlatRanges.Dispose();
            if (m_Queue.IsCreated)
                m_Queue.Dispose();
            if (m_RanBurst.IsCreated)
                m_RanBurst.Dispose();
        }

        /// <summary>m_Flat into the job's arrays (BuildDrawn, after Draw completed the last job).</summary>
        private void CopyFlat()
        {
            int n = m_Flat.Points.Count, t = m_Flat.Ranges.Count;
            if (m_FlatPoints.Length < n)
            {
                int size = math.max(n, 2 * m_FlatPoints.Length);
                m_FlatPoints.Dispose();
                m_FlatColors.Dispose();
                m_FlatPoints = new NativeArray<float3>(size, Allocator.Persistent);
                m_FlatColors = new NativeArray<float4>(size, Allocator.Persistent);
            }
            if (m_FlatRanges.Length < t)
            {
                int size = math.max(t, 2 * m_FlatRanges.Length);
                m_FlatRanges.Dispose();
                m_FlatRanges = new NativeArray<TrailOverlayRange>(size, Allocator.Persistent);
            }
            for (int i = 0; i < n; i++)
            {
                m_FlatPoints[i] = m_Flat.Points[i];
                m_FlatColors[i] = m_Flat.Colors[i];
            }
            for (int i = 0; i < t; i++)
                m_FlatRanges[i] = m_Flat.Ranges[i];
            m_FlatTrails = t;
        }

        /// <summary>The frame's draw job: the built trails (<paramref name="hover"/> brighter, <paramref name="skip"/> left out), then the
        /// queued calls. When the layout guard found a struct the job holds resized by a game patch, the same Execute runs on the main thread
        /// after the buffer's writers (managed code reads the live layout).</summary>
        private void ScheduleOverlay(int hover, int skip)
        {
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);   // OverlayRenderSystem.cs:603-634
            var job = new TrailOverlayBurst.DrawJob
            {
                Points = m_FlatPoints,
                Colors = m_FlatColors,
                Ranges = m_FlatRanges,
                Trails = m_FlatTrails,
                Hover = hover,
                Skip = skip,
                Queue = m_Queue.AsArray(),
                QueueCount = m_Queue.Length,
                RanBurst = m_RanBurst,
                Overlay = buffer,
            };
            if (GameLayoutGuardSystem.BurstOk(nameof(TrailOverlayBurst)))
            {
                m_DrawJob = job.Schedule(deps);       // after every earlier overlay writer
                m_Overlay.AddBufferWriter(m_DrawJob);  // :636-639; OverlayRenderSystem completes it in its update (:738-741)
                JobHandle.ScheduleBatchedJobs();      // start it now, as vanilla tools do (ObjectToolSystem); else it waits for the next flush
            }
            else
            {
                deps.Complete();   // a main-thread write: the earlier writers first, no AddBufferWriter
                job.Execute();
                m_DrawJob = default;
            }
        }
    }
}
