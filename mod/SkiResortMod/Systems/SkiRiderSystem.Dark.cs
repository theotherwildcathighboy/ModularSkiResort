// The sunset rule at the lifts: a lift whose top reaches unlit trails only (SkiCarrierSystem.PublishTopBlocked) takes no new guests from
// sunset on (DaylightRules.ClosesLift). Its line goes to another lift or home like at any close, riders on its chairs ride up and ski down
// (never the top block: that one takes riders off the chairs), and it rests once empty. Before sunrise its line waits.
// A patroller ignores the dark: it boards, and the resting lift starts again for it (LiftLoopHold.IdleForGate).
// Memory only. One "Riders [dark]" line per change of the phase.

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public partial class SkiRiderSystem
    {
        private SkiDaylightSystem m_Daylight;
        private SkiDaylightSystem DaylightSystem => m_Daylight ??= World.GetOrCreateSystemManaged<SkiDaylightSystem>();

        private readonly HashSet<Entity> m_TopUnlit = new HashSet<Entity>();   // base stations
        private DarkPhase m_DarkPhase;

        /// <summary>The lift's top reaches open trails, none of them lit: it runs in daylight only. False before the first graph and for a
        /// tram.</summary>
        internal bool IsTopUnlit(Entity baseStation) => m_TopUnlit.Contains(baseStation);

        /// <summary>The lift takes no new guests because its trails are dark (DaylightRules.ClosesLift).</summary>
        internal bool IsDarkClosed(Entity baseStation) => DaylightRules.ClosesLift(m_TopUnlit.Contains(baseStation), m_DarkPhase);

        /// <summary>No boarding for guests at this lift for the dark: closed for the evening, or before sunrise.</summary>
        private bool DarkNow(Entity baseStation) => m_DarkPhase != DarkPhase.Day && m_TopUnlit.Contains(baseStation);

        /// <summary>The unlit tops of a graph pass. A change moves the hub word, the ski day's lift term and the lines at once.</summary>
        internal void SetTopUnlit(HashSet<Entity> bases)
        {
            if (bases == null ? m_TopUnlit.Count == 0 : m_TopUnlit.SetEquals(bases))
                return;
            DirtyUnlit();
            m_TopUnlit.Clear();
            if (bases != null)
                m_TopUnlit.UnionWith(bases);
            DirtyUnlit();
        }

        private void DirtyUnlit()
        {
            ServiceRevision++;
            foreach (Entity b in m_TopUnlit)
                m_DirtyLines.Add(b);
        }

        /// <summary>Every frame of the day update: one compare. At sunset the lines of the unlit lifts leave through the line pass, inside
        /// its release and visibility budgets.</summary>
        private void DarkStep()
        {
            DarkPhase phase = DaylightSystem.Phase;
            if (phase == m_DarkPhase)
                return;
            DarkPhase was = m_DarkPhase;
            m_DarkPhase = phase;
            DirtyUnlit();
            Mod.Log.Info($"Riders [dark]: {was} -> {phase}; {m_TopUnlit.Count} lift(s) with unlit trails only at the top " +
                         $"{(phase == DarkPhase.Evening ? "take no new guests" : phase == DarkPhase.Morning ? "wait for sunrise" : "run")}, " +
                         $"at frame {m_Simulation.frameIndex}");
        }

        /// <summary>A patroller of the evening sweep, on its first ride or on a later lap (a lap's rider entry is a plain one).</summary>
        private static bool OnPatrolDuty(Rider r) =>
            r.Patrol || (!r.Day && SkiPatrolSweepSystem.Current != null && SkiPatrolSweepSystem.Current.IsOnPatrol(r.Body));

        /// <summary>The lift stands still only because nobody needs it (outside the carriers' hours, or its trails are dark): a patroller in
        /// its line starts it again, so its next lap may end here.</summary>
        private bool RestsForPatrol(Entity baseStation)
        {
            if (!m_BaseLoop.TryGetValue(baseStation, out int l) || m_Loops[l].Vehicles.Length == 0 || ClosedByDay(baseStation))
                return false;
            return IsDarkClosed(baseStation) || (m_Charge != null && m_Charge.RestsOutOfHours(baseStation, m_Loops[l].Top));
        }

        private void ForgetDark()
        {
            m_TopUnlit.Clear();   // entity indices are reused across loads (the graph publishes again after the load)
            m_DarkPhase = DarkPhase.Day;
        }
    }
}
