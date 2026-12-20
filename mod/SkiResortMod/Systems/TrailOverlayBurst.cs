// The trail tool's overlay, written by one Burst job per frame, as vanilla's AreaBorderRenderSystem does (GetBuffer(out deps), a job on
// deps, AddBufferWriter(handle); OverlayRenderSystem.cs:603-639, AreaBorderRenderSystem.cs:704-707, 1.7.0f1 :896-899). OverlayRenderSystem completes the
// writers in its own update (OverlayRenderSystem.cs:738-741).
//   * The built trails: TrailOverlayKernel.DrawBuilt over NativeArray copies of the tool's TrailOverlayFlat (rebuilt with BuildDrawn).
//   * Everything else the tool draws (junctions, bowls, the cursor ring, pending pieces, the stroke, the live shape, handles, snaps) is
//     queued on the main thread as TrailOverlayCmd (TrailOverlayQueue: the same calls as the Buffer's) and replayed after the built trails.
//     So the line order is the main thread's: a translucent line blends in buffer order.
// Burst reads OverlayRenderSystem.Buffer and its lists at the layout baked into our Burst library. When a game patch resized one of them
// (GameLayoutGuardSystem.BurstOk is false), the tool completes the writers and runs the same Execute on the main thread (managed code
// reads the live layout): the same lines, at the old cost.
// Test host: tests/TrailBatch TB-OV7 (the kernel against the managed loop, the wiring).

using Colossal.Mathematics;
using Game.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    /// <summary>The draw calls the trail tool's overlay code makes, with the Buffer's signatures: the job queue (TrailOverlayQueue) or the
    /// overlay buffer itself (OverlayBufferDraw, the cat track tool).</summary>
    internal interface IOverlayDraw
    {
        void DrawLine(Color outlineColor, Color fillColor, float outlineWidth, OverlayRenderSystem.StyleFlags styleFlags, Line3.Segment line,
                      float width, float2 roundness);
        void DrawDashedLine(Color outlineColor, Color fillColor, float outlineWidth, OverlayRenderSystem.StyleFlags styleFlags,
                            Line3.Segment line, float width, float dashLength, float gapLength);
        void DrawDashedLine(Color outlineColor, Color fillColor, float outlineWidth, OverlayRenderSystem.StyleFlags styleFlags,
                            Line3.Segment line, float width, float dashLength, float gapLength, float2 roundness);
        void DrawCircle(Color outlineColor, Color fillColor, float outlineWidth, OverlayRenderSystem.StyleFlags styleFlags, float2 direction,
                        float3 position, float diameter);
    }

    /// <summary>The overlay buffer itself (a main-thread writer that completed the buffer's dependency).</summary>
    internal readonly struct OverlayBufferDraw : IOverlayDraw
    {
        private readonly OverlayRenderSystem.Buffer m_Buffer;

        public OverlayBufferDraw(OverlayRenderSystem.Buffer buffer)
        {
            m_Buffer = buffer;
        }

        public void DrawLine(Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, Line3.Segment l, float w, float2 r) =>
            m_Buffer.DrawLine(o, f, ow, s, l, w, r);

        public void DrawDashedLine(Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, Line3.Segment l, float w, float dash, float gap) =>
            m_Buffer.DrawDashedLine(o, f, ow, s, l, w, dash, gap);

        public void DrawDashedLine(Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, Line3.Segment l, float w, float dash, float gap,
                                   float2 r) =>
            m_Buffer.DrawDashedLine(o, f, ow, s, l, w, dash, gap, r);

        public void DrawCircle(Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, float2 dir, float3 p, float d) =>
            m_Buffer.DrawCircle(o, f, ow, s, dir, p, d);
    }

    /// <summary>The trail tool's main-thread overlay calls, queued for the draw job (a copy shares the list). The dashed overload without a
    /// roundness passes 0, 0, as the Buffer's does (OverlayRenderSystem.cs:218-221).</summary>
    internal readonly struct TrailOverlayQueue : IOverlayDraw
    {
        private readonly NativeList<TrailOverlayCmd> m_List;

        public TrailOverlayQueue(NativeList<TrailOverlayCmd> list)
        {
            m_List = list;
        }

        public int Count => m_List.Length;

        private static float4 F(Color c) => new float4(c.r, c.g, c.b, c.a);

        private void Add(byte kind, Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, float3 a, float3 b, float w, float2 r,
                         float dash, float gap)
        {
            var c = new TrailOverlayCmd
            {
                Kind = kind, Style = (int)s, Outline = F(o), Fill = F(f), OutlineWidth = ow, A = a, B = b, Width = w, Round = r, Dash = dash,
                Gap = gap,
            };
            m_List.Add(c);
        }

        public void DrawLine(Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, Line3.Segment l, float w, float2 r) =>
            Add(TrailOverlayCmd.Line, o, f, ow, s, l.a, l.b, w, r, 0f, 0f);

        public void DrawDashedLine(Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, Line3.Segment l, float w, float dash, float gap) =>
            Add(TrailOverlayCmd.Dashed, o, f, ow, s, l.a, l.b, w, default, dash, gap);

        public void DrawDashedLine(Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, Line3.Segment l, float w, float dash, float gap,
                                   float2 r) =>
            Add(TrailOverlayCmd.Dashed, o, f, ow, s, l.a, l.b, w, r, dash, gap);

        public void DrawCircle(Color o, Color f, float ow, OverlayRenderSystem.StyleFlags s, float2 dir, float3 p, float d) =>
            Add(TrailOverlayCmd.Circle, o, f, ow, s, p, default, d, dir, 0f, 0f);
    }

    /// <summary>The trail tool's draw job, in a class of its own (not a system): when a game patch resized a struct it holds
    /// (GameLayoutGuardSystem.BurstOk is false), the tool runs Execute on the main thread instead, so the overlay never stops.</summary>
    internal static class TrailOverlayBurst
    {
        [BurstCompile]
        internal struct DrawJob : IJob
        {
            [ReadOnly] public NativeArray<float3> Points;
            [ReadOnly] public NativeArray<float4> Colors;
            [ReadOnly] public NativeArray<TrailOverlayRange> Ranges;
            public int Trails, Hover, Skip;
            /// <summary>The main thread's calls of this frame, drawn after the built trails.</summary>
            [ReadOnly] public NativeArray<TrailOverlayCmd> Queue;
            public int QueueCount;
            /// <summary>[0] = 1 when this ran as Burst code, 0 when managed (the [cost] line).</summary>
            public NativeArray<int> RanBurst;
            public OverlayRenderSystem.Buffer Overlay;

            public void Execute()
            {
                RanBurst[0] = 1;
                MarkManaged(RanBurst);
                var data = new Data { Points = Points, Colors = Colors, Ranges = Ranges, Count = Trails };
                var sink = new Sink { Overlay = Overlay };
                TrailOverlayKernel.DrawBuilt(ref data, ref sink, Hover, Skip);
                for (int i = 0; i < QueueCount; i++)
                    sink.Draw(Queue[i]);
            }

            [BurstDiscard]
            private static void MarkManaged(NativeArray<int> b)
            {
                b[0] = 0;   // discarded by Burst: only managed code clears the flag
            }

            private struct Data : ITrailOverlayData
            {
                public NativeArray<float3> Points;
                public NativeArray<float4> Colors;
                public NativeArray<TrailOverlayRange> Ranges;
                public int Count;

                public int Trails => Count;
                public TrailOverlayRange Range(int trail) => Ranges[trail];
                public float3 Point(int index) => Points[index];
                public float4 Color(int index) => Colors[index];
            }

            private struct Sink : ITrailOverlaySink
            {
                public OverlayRenderSystem.Buffer Overlay;

                public void Draw(in TrailOverlayCmd c)
                {
                    var o = new Color(c.Outline.x, c.Outline.y, c.Outline.z, c.Outline.w);
                    var f = new Color(c.Fill.x, c.Fill.y, c.Fill.z, c.Fill.w);
                    var s = (OverlayRenderSystem.StyleFlags)c.Style;
                    if (c.Kind == TrailOverlayCmd.Circle)
                        Overlay.DrawCircle(o, f, c.OutlineWidth, s, c.Round, c.A, c.Width);
                    else if (c.Kind == TrailOverlayCmd.Dashed)
                        Overlay.DrawDashedLine(o, f, c.OutlineWidth, s, new Line3.Segment(c.A, c.B), c.Width, c.Dash, c.Gap, c.Round);
                    else
                        Overlay.DrawLine(o, f, c.OutlineWidth, s, new Line3.Segment(c.A, c.B), c.Width, c.Round);
                }
            }
        }
    }
}
