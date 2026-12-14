// SkiRiderSystem.RingWarm: the base ring of every lift base with no walk lane within 100 m, searched ahead of the first release that
// needs it, a slice per frame. A release with no walk lane near it falls back to its base's ring (BaseLanes), a tree search out to
// 1.6 km, too long for one frame in a big city. Searched here (SkiCustodyRules.RingSteps, at most RingStepMs of lane work a frame,
// a tree query alone in its frame), the ring waits in m_BaseLanes, checked at each pick as any kept ring. A release before the warm
// reaches its base searches the ring in its frame as before. The warm runs once per load after the spot warm and again each time the
// rings are dropped (BaseLanesKeepFrames). One "Riders [ring warm]" line per load.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>The lane work (items expanded, lanes tested) of one warm step stops past this; a tree query runs alone in its step.</summary>
        private const double RingStepMs = 1.0;

        private readonly Queue<Entity> m_RingQueue = new Queue<Entity>();
        private readonly HashSet<Entity> m_RingQueued = new HashSet<Entity>();
        private SkiCustodyRules.RingSteps<Entity> m_RingSteps;
        private Entity m_RingBase;
        private float3 m_RingAt;
        private bool m_RingArmed, m_RingBusy, m_RingLogged;
        private int m_RingWarmed, m_RingNone, m_RingHasLanes, m_RingTaken, m_RingStepCount, m_RingFrames;
        private double m_RingMs, m_RingStepMaxMs, m_RingQueryMaxMs;
        private string m_RingRings;

        private void ForgetRingWarm()
        {
            m_RingQueue.Clear();
            m_RingQueued.Clear();
            m_RingArmed = m_RingBusy = m_RingLogged = false;
            m_RingBase = Entity.Null;
            m_RingWarmed = m_RingNone = m_RingHasLanes = m_RingTaken = m_RingStepCount = m_RingFrames = 0;
            m_RingMs = m_RingStepMaxMs = m_RingQueryMaxMs = 0.0;
            m_RingRings = null;
        }

        /// <summary>Every known base into the warm's queue (once each while queued). Arms the warm for the load.</summary>
        private void QueueRingWarm()
        {
            m_RingArmed = true;
            foreach (Entity b in m_Bases)
                if (m_RingQueued.Add(b))
                    m_RingQueue.Enqueue(b);
        }

        /// <summary>A base new to the loops after the warm was armed (a lift built in the game) joins the queue.</summary>
        private void QueueRingWarm(Entity baseStation)
        {
            if (m_RingArmed && baseStation != Entity.Null && m_RingQueued.Add(baseStation))
                m_RingQueue.Enqueue(baseStation);
        }

        /// <summary>One frame of the warm: a base's station lanes checked (it needs no ring when it has any), or one step of its ring.</summary>
        private void StepRingWarm()
        {
            if (!m_RingArmed)
                return;
            RollBaseRings(m_Simulation.frameIndex);
            if (!m_RingBusy && m_RingQueue.Count == 0)
                return;
            long t0 = Stopwatch.GetTimestamp();
            if (!m_RingBusy)
                StartNextRing();
            else
            {
                bool done = m_RingSteps.Step(units => SkiFrameCost.Ms(t0) >= RingStepMs);
                m_RingStepCount++;
                if (done)
                    FinishRing();
            }
            double ms = SkiFrameCost.Ms(t0);
            m_RingMs += ms;
            m_RingStepMaxMs = Math.Max(m_RingStepMaxMs, ms);
            m_RingFrames++;
            if (!m_RingBusy && m_RingQueue.Count == 0 && !m_RingLogged)
            {
                m_RingLogged = true;
                LogAfterFrame(FormattableString.Invariant(
                    $"Riders [ring warm]: {m_RingWarmed} base(s) with no walk lane within {SkiCustodyRules.NearLaneRangeM:F0} m searched ahead of a release ") +
                    FormattableString.Invariant($"(rings {m_RingRings ?? "none"}; {m_RingNone} with no walk lane within {SkiCustodyRules.BaseLaneRangesM[SkiCustodyRules.BaseLaneRangesM.Length - 1]:F0} m), ") +
                    FormattableString.Invariant($"{m_RingHasLanes} with station lanes, {m_RingTaken} searched by a release first; {m_RingStepCount} step(s) over {m_RingFrames} frame(s), ") +
                    FormattableString.Invariant($"{m_RingMs:F2} ms in all, worst frame {m_RingStepMaxMs:F2} ms (worst tree query {m_RingQueryMaxMs:F2} ms), at frame {m_Simulation.frameIndex}"));
            }
        }

        /// <summary>The next queued base: skipped when its ring is kept already or it has station lanes (one 100 m search), else its ring
        /// search starts at the next frame.</summary>
        private void StartNextRing()
        {
            Entity b = m_RingQueue.Dequeue();
            m_RingQueued.Remove(b);
            if (m_BaseLanes.ContainsKey(b))
            {
                m_RingTaken++;
                return;
            }
            bool known;
            float3 at;
            if (Live(b) && EntityManager.TryGetComponent(b, out Transform t))
            {
                at = t.m_Position;
                known = true;
            }
            else
                known = m_StationPos.TryGetValue(b, out at);
            if (!known)
                return;
            List<SkiCustodyRules.WalkLane> own = StationLanes(b);
            if (own == null || own.Count > 0)
            {
                m_RingHasLanes++;
                return;
            }
            m_RingSteps ??= new SkiCustodyRules.RingSteps<Entity>(
                new Action<float, List<Entity>>[]
                {
                    (range, into) => RingQuery(range, true, into),
                    (range, into) => RingQuery(range, false, into),
                },
                (e, found) => LanesOf(e, true, found),
                (l, range) => WithinRange(l, m_RingAt, range));
            m_RingBase = b;
            m_RingAt = at;
            m_RingSteps.Start();
            m_RingBusy = true;
        }

        /// <summary>One tree query of the ring under way, timed for the line.</summary>
        private void RingQuery(float range, bool nets, List<Entity> into)
        {
            long q0 = Stopwatch.GetTimestamp();
            CollectAround(m_RingAt, range, nets, into);
            m_RingQueryMaxMs = Math.Max(m_RingQueryMaxMs, SkiFrameCost.Ms(q0));
        }

        /// <summary>The finished ring goes into m_BaseLanes, unless a release searched that base meanwhile.</summary>
        private void FinishRing()
        {
            m_RingBusy = false;
            if (m_BaseLanes.ContainsKey(m_RingBase))
            {
                m_RingTaken++;
                return;
            }
            m_BaseLanes[m_RingBase] = new List<SkiCustodyRules.WalkLane>(m_RingSteps.Lanes);
            m_BaseSearches++;
            m_RingWarmed++;
            if (m_RingSteps.Ring < 0)
                m_RingNone++;
            string ring = m_RingSteps.Ring < 0 ? "none" : FormattableString.Invariant($"{SkiCustodyRules.BaseLaneRangesM[m_RingSteps.Ring]:F0} m");
            m_RingRings = m_RingRings == null ? ring : m_RingRings + ", " + ring;
        }

        /// <summary>The base rings are kept BaseLanesKeepFrames (they are points, not lane entities); then they are dropped and, once the
        /// warm is armed, searched again ahead of the releases.</summary>
        private void RollBaseRings(uint now)
        {
            if (now - m_BaseLanesFrame <= BaseLanesKeepFrames)
                return;
            m_BaseLanes.Clear();
            m_BaseLanesFrame = now;
            if (m_RingArmed)
            {
                m_RingBusy = false;   // a ring under way restarts from the queue: its base is queued again below
                QueueRingWarm();
            }
        }
    }
}
