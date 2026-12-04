// The custody core's read view of the chair loops (1.1 L1, SkiRiderSystem). Read-only: the loops' stations, their carriers and the hold
// gate of the last poll. SkiRiderSystem copies the carrier lists only when RiderRebuilds changes (a rebuild can respawn the whole fleet
// with the same count: a reconnect, ChairPinSystem.cs:140), and reads the gate every hold poll.

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem
    {
        /// <summary>Rebuilds of the loop cache this load (0 after a load until the first rebuild). A change means the carrier lists changed.</summary>
        internal int RiderRebuilds => m_DiagRebuilds;

        /// <summary>The power / closed gate is live: Game mode, the census armed and built (PollHolds' "ready"). False = every loop runs
        /// (fail open), so the custody debounce must not count a Hold.</summary>
        internal bool RiderGateReady => m_HoldInGame && m_HoldCensus != null && m_HoldCensus.IsArmed && m_HoldCensus.Builds > 0;

        /// <summary>Appends every loop with its carriers (copies). Loops of the current cache only.</summary>
        internal void CopyRideLoops(List<RideLoop> into)
        {
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                into.Add(new RideLoop
                {
                    Base = loop.m_BaseStation,
                    Top = loop.m_TopStation,
                    TypeIndex = loop.m_TypeIndex,
                    Shuttle = false,
                    Vehicles = loop.m_Chairs.ToArray(),
                });
            }
        }

        /// <summary>The gate of the loop between these stations at the last hold poll: held (no power or closed) and whether its census row
        /// was known. False / false when the pair is not in the cache.</summary>
        internal bool TryGetRideGate(Entity baseStation, Entity topStation, out bool held, out bool rowKnown)
        {
            if (m_Holds.TryGetValue(HoldKey(baseStation, topStation), out LoopHold hold) && hold.Seen)
            {
                held = hold.Held;
                rowKnown = hold.RowKnown;
                return true;
            }
            held = rowKnown = false;
            return false;
        }
    }
}
