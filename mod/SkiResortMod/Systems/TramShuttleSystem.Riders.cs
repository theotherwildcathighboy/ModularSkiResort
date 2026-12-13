// The custody core's read view of the tram shuttles (SkiRiderSystem). Riders stand in the tram cabin (the passenger box,
// custody kind 3); the rope trolley (SkiTramCarriage) carries nobody. Read-only.

using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class TramShuttleSystem
    {
        /// <summary>The rider revision: moves when a rebuild handed out another ride view (CopyRideLoops) than the last one, and at every
        /// load. A watchdog pass that rebuilds the same view does not move it (SkiRiderSystem.LiftsRevision follows it). A change means the
        /// cabin lists changed.</summary>
        internal int RiderRebuilds => m_RiderRevision;

        private int m_RiderRevision;
        private ulong m_RideSignature = RideRevisionRules.Unbuilt;
        private int m_DiagRideSkips;   // rebuilds this load that handed out the same ride view (no revision move)
        private readonly List<RideLoop> m_RideScratch = new List<RideLoop>();

        /// <summary>At the end of Rebuild: the revision moves only when the ride view changed.</summary>
        private void NoteRideView()
        {
            m_RideScratch.Clear();
            CopyRideLoops(m_RideScratch);
            int before = m_RiderRevision;
            m_RiderRevision = RideRevisionRules.Next(m_RiderRevision, ref m_RideSignature, RideLoopSignature.Of(m_RideScratch));
            if (m_RiderRevision == before)
                m_DiagRideSkips++;
            m_RideScratch.Clear();
        }

        /// <summary>A load cleared the shuttles: the revision moves once, and the first rebuild moves it again.</summary>
        private void ResetRideView()
        {
            m_RiderRevision = unchecked(m_RiderRevision + 1);
            m_RideSignature = RideRevisionRules.Unbuilt;
            m_DiagRideSkips = 0;
        }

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

        /// <summary>The cabin stands at its shuttle's base dock now (ShuttleProfile.CabinAtBaseDock of the leg the last move pass
        /// wrote, Running or Held). False for a Parked shuttle, an unknown state or a cabin of no shuttle.</summary>
        internal bool CabinDocksAtBase(Entity cabin)
        {
            for (int r = 0; r < m_Runs.Count; r++)
            {
                Run run = m_Runs[r];
                for (int c = 0; c < run.Cabin.Length; c++)
                    if (run.Cabin[c] == cabin)
                        return run.StateKnown && run.State != ShuttleState.Parked && ShuttleProfile.CabinAtBaseDock(run.Leg) == c;
            }
            return false;
        }

        /// <summary>The custody core emptied a cabin at a Close: the next power poll re-gates at once, so the tram holds at the dock
        /// before the dwell ends (no empty trip up, no snap back from the line).</summary>
        internal void RegateSoon() => m_PowerPollFrame = uint.MaxValue;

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
