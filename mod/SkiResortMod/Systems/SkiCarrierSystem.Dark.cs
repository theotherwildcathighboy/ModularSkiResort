// The sunset rule in the skiers' route choice (DaylightRules): a dark trail (no lights, the sun is down) stays open in the catalog and in the
// graph, so score, billing, the hub's reach and the patrol see it, but a skier takes it only when no lit way on is left: whoever is up at
// sunset skis down. Applied at the four choices: the top, a run's end, a fork and the lift spread. No graph pass at dusk.

using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    public partial class SkiCarrierSystem
    {
        private SkiDaylightSystem m_Daylight;
        private DarkPhase m_DarkPhase;
        private readonly List<Candidate> m_LitScratch = new List<Candidate>();
        private int m_DarkPassedOver;   // choices this load that left a dark trail out

        /// <summary>Once a frame, before the riders and the skiers choose.</summary>
        private void DarkStep()
        {
            m_Daylight ??= World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            m_DarkPhase = m_Daylight.Phase;
        }

        private bool IsDark(Spine sp) => DaylightRules.TrailDark(sp.Owner.Lit, m_DarkPhase);

        /// <summary>The top's runs a skier may take now: all of them by day. In the dark the lit ones, once one of them (or
        /// <paramref name="litLiftOn"/>, a transfer to a lift with a way home) leads on; else all of them.</summary>
        private List<Candidate> LitRoutes(List<Candidate> list, bool litLiftOn)
        {
            if (m_DarkPhase == DarkPhase.Day)
                return list;
            bool lit = litLiftOn, dark = false;
            foreach (Candidate k in list)
            {
                dark |= IsDark(k.Spine);
                lit |= !IsDark(k.Spine) && k.Spine.Reach;
            }
            if (!dark || !lit)
                return list;
            m_LitScratch.Clear();
            foreach (Candidate k in list)
                if (DaylightRules.RouteAllowed(IsDark(k.Spine), lit))
                    m_LitScratch.Add(k);
            m_DarkPassedOver++;
            return m_LitScratch;
        }

        /// <summary>A gathered transfer leads to a lift with a way home (its lift takes riders: a dark one does not).</summary>
        private bool LitTransfer()
        {
            for (int i = 0; i < m_XferHome.Count; i++)
                if (m_XferHome[i])
                    return true;
            return false;
        }
    }
}
