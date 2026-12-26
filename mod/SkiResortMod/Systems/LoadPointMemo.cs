// The load points of the chair loops, kept between two loop-cache rebuilds (ChairPinSystem.Riders.cs TryLoadPoint). The watchdog rebuilds an
// unchanged loop every 4096 simulation frames, and SkiLiftDayRules.FindLoadPoint samples the rope about 390 times per loop. A kept point is
// reused only when every input of that search is the same bit for bit: the loop's length and segments and both stations' positions.
// Pure (tests/MoverBench B-7).

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class LoadPointMemo
    {
        private struct Entry
        {
            public double Length;
            public float3 BasePosition, TopPosition;
            public LiftLoopCache.Segment[] Segments;
            public bool Known;   // the search's own result (false = no up-lane sample)
            public float3 Point, Dir;
            public double At;   // the point's loop distance
        }

        private readonly Dictionary<(Entity Base, Entity Top), Entry> m_Entries = new Dictionary<(Entity, Entity), Entry>();

        /// <summary>Loops answered from the memo / searched, since Clear (dev dump).</summary>
        public int Hits { get; private set; }
        public int Searches { get; private set; }

        public void Clear()
        {
            m_Entries.Clear();
            Hits = Searches = 0;
        }

        /// <summary>FindLoadPoint's result for this loop: kept when the geometry is unchanged, else searched and kept.</summary>
        public bool Find(LiftLoopCache.Loop loop, float3 basePosition, float3 topPosition, int samples, out float3 point, out float3 dir) =>
            Find(loop, basePosition, topPosition, samples, out point, out dir, out _);

        /// <summary>Find, with the point's loop distance.</summary>
        public bool Find(LiftLoopCache.Loop loop, float3 basePosition, float3 topPosition, int samples, out float3 point, out float3 dir, out double at) =>
            Find((loop.m_BaseStation, loop.m_TopStation), loop, basePosition, topPosition, samples, out point, out dir, out at);

        private bool Find((Entity, Entity) key, LiftLoopCache.Loop loop, float3 basePosition, float3 topPosition, int samples, out float3 point, out float3 dir,
                          out double at)
        {
            if (m_Entries.TryGetValue(key, out Entry entry) && Same(entry, loop, basePosition, topPosition))
            {
                Hits++;
                point = entry.Point;
                dir = entry.Dir;
                at = entry.At;
                return entry.Known;
            }
            Searches++;
            bool known = Search(loop, basePosition, topPosition, samples, out point, out dir, out at);
            m_Entries[key] = new Entry
            {
                Length = loop.m_Length,
                BasePosition = basePosition,
                TopPosition = topPosition,
                Segments = loop.m_Segments.ToArray(),
                Known = known,
                Point = point,
                Dir = dir,
                At = at,
            };
            return known;
        }

        /// <summary>The mirror at the top: the point of the straight down lane nearest the top station, for the ride down. The same search
        /// with the two stations swapped, kept under the swapped key.</summary>
        public bool FindAtTop(LiftLoopCache.Loop loop, float3 basePosition, float3 topPosition, int samples, out float3 point, out float3 dir) =>
            Find((loop.m_TopStation, loop.m_BaseStation), loop, topPosition, basePosition, samples, out point, out dir, out _);

        /// <summary>The search itself (the point of the straight up lane nearest the base station in plan).</summary>
        public static bool Search(LiftLoopCache.Loop loop, float3 basePosition, float3 topPosition, int samples, out float3 point, out float3 dir) =>
            Search(loop, basePosition, topPosition, samples, out point, out dir, out _);

        private static bool Search(LiftLoopCache.Loop loop, float3 basePosition, float3 topPosition, int samples, out float3 point, out float3 dir, out double at)
        {
            point = dir = float3.zero;
            float2 up = math.normalizesafe(topPosition.xz - basePosition.xz);
            if (!SkiLiftDayRules.FindLoadPoint(loop.m_Length, samples, basePosition.xz, up,
                    (double s, out float3 p, out float3 tan) => LiftLoopCache.Sample(loop, s, out p, out tan), out at))
                return false;
            LiftLoopCache.Sample(loop, at, out point, out dir);
            return true;
        }

        private static bool Same(in Entry entry, LiftLoopCache.Loop loop, float3 basePosition, float3 topPosition)
        {
            if (entry.Length != loop.m_Length || !entry.BasePosition.Equals(basePosition) || !entry.TopPosition.Equals(topPosition) ||
                entry.Segments.Length != loop.m_Segments.Count)
                return false;
            for (int i = 0; i < entry.Segments.Length; i++)
            {
                LiftLoopCache.Segment a = entry.Segments[i], b = loop.m_Segments[i];
                // Every field LiftLoopCache.Sample reads (m_Owner is not one).
                if (a.m_IsArc != b.m_IsArc || a.m_Reversed != b.m_Reversed || a.m_Length != b.m_Length || a.m_CumStart != b.m_CumStart ||
                    a.m_ArcRadius != b.m_ArcRadius || a.m_ArcEase != b.m_ArcEase || !a.m_ArcCenter.Equals(b.m_ArcCenter) || !a.m_ArcU.Equals(b.m_ArcU) || !a.m_ArcB.Equals(b.m_ArcB) ||
                    !a.m_Bezier.a.Equals(b.m_Bezier.a) || !a.m_Bezier.b.Equals(b.m_Bezier.b) ||
                    !a.m_Bezier.c.Equals(b.m_Bezier.c) || !a.m_Bezier.d.Equals(b.m_Bezier.d))
                    return false;
            }
            return true;
        }
    }
}
