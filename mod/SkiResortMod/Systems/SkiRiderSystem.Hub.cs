// SkiRiderSystem, the hub's read (1.1 L3, contract 64). The Lifts view names riders and the Follow button picks one; neither may name a
// rider the player cannot see. Since L2 the Line state also holds the day skiers on the way (walking to the line or skiing down for the
// next lap, hidden: ReadyAt in the future) and the ones leaving, so RidersOf(Line) is not "standing in the line". This read splits them
// the way DayCounts does (standing = Line, not leaving, ready). Main thread; one pass over the rider table.

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>The visible riders of the lift at this base station, appended per group: on its carriers (Chair), held after a rebuild
        /// (Holding) and standing in its line (Line, ready, not leaving). Riders on the way and leaving are left out (hidden or walking
        /// off). Any list may be null.</summary>
        public void HubRiders(Entity baseStation, List<Entity> chair, List<Entity> held, List<Entity> standing)
        {
            uint now = m_Simulation.frameIndex;
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Host != baseStation)
                    continue;
                switch (r.State)
                {
                    case CustodyState.Chair:
                        chair?.Add(r.Body);
                        break;
                    case CustodyState.Holding:
                        held?.Add(r.Body);
                        break;
                    case CustodyState.Line:
                        if (!r.Leaving && SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                            standing?.Add(r.Body);
                        break;
                }
            }
        }
    }
}
