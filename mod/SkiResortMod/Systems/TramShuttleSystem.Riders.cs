// The custody core's read view of the tram shuttles (1.1 L1, SkiRiderSystem). Riders stand in the tram cabin (the passenger box,
// custody kind 3); the rope trolley (SkiTramCarriage) carries nobody. Read-only.

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TramShuttleSystem
    {
        /// <summary>Shuttle rebuilds this load. A change means the cabin lists changed.</summary>
        internal int RiderRebuilds => m_DiagRebuilds;

        /// <summary>Appends every shuttle with its cabins (Parked shuttles too: their cabins can hold riders).</summary>
        internal void CopyRideLoops(List<RideLoop> into)
        {
            for (int r = 0; r < m_Runs.Count; r++)
            {
                Run run = m_Runs[r];
                var cabins = new List<Entity>(2);
                for (int c = 0; c < run.Cabin.Length; c++)
                    if (run.Cabin[c] != Entity.Null)
                        cabins.Add(run.Cabin[c]);
                into.Add(new RideLoop
                {
                    Base = run.Base,
                    Top = run.Top,
                    TypeIndex = run.Def != null ? run.Def.Index : -1,
                    Shuttle = true,
                    Vehicles = cabins.ToArray(),
                });
            }
        }

        /// <summary>The gate of the shuttle between these stations: held (no power or closed) and whether its census row was found.</summary>
        internal bool TryGetRideGate(Entity baseStation, Entity topStation, out bool held, out bool rowKnown)
        {
            for (int r = 0; r < m_Runs.Count; r++)
            {
                Run run = m_Runs[r];
                if ((run.Base == baseStation && run.Top == topStation) || (run.Base == topStation && run.Top == baseStation))
                {
                    held = run.StateKnown && run.State == ShuttleState.Held;
                    rowKnown = run.RowFound;
                    return true;
                }
            }
            held = rowKnown = false;
            return false;
        }
    }
}
