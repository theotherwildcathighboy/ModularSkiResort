// The custody core's read view of the chair loops (SkiRiderSystem). Read-only: the loops' stations, their carriers and the hold
// gate of the last poll. SkiRiderSystem copies the carrier lists only when RiderRebuilds changes (a rebuild can respawn the whole fleet
// with the same count: a reconnect, FullPassRetryFrames), and reads the gate every hold poll. RiderRebuilds moves only when the
// ride view changed (RideRevisionRules: the carriers' entity versions are in the signature, so a same-count respawn still moves it).

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class ChairPinSystem
    {
        /// <summary>The rider revision: moves when a loop-cache rebuild handed out another ride view (CopyRideLoops) than the last one, and at
        /// every load. A watchdog pass (WatchdogIntervalFrames) that rebuilds the same view does not move it, so SkiRiderSystem.LiftsRevision
        /// and its readers stay put. A change means the carrier lists changed.</summary>
        internal int RiderRebuilds => m_RiderRevision;

        private int m_RiderRevision;
        private ulong m_RideSignature = RideRevisionRules.Unbuilt;
        private int m_DiagRideSkips;   // rebuilds this load that handed out the same ride view (no revision move)
        private int m_DiagRideReorders;   // of those, rebuilds whose lists came in another order
        private ulong m_RideOrder;        // diagnostics: the list-order hash of the last rebuild
        private readonly List<RideLoop> m_RideScratch = new List<RideLoop>();

        /// <summary>After BuildLoopCache: the revision moves only when the ride view changed. The signature is order-free; a
        /// rebuild that only reordered the carriers or loops counts in reorderedRideView (dev dump).</summary>
        private void NoteRideView()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_RideScratch.Clear();
            CopyRideLoops(m_RideScratch);
            int before = m_RiderRevision;
            m_RiderRevision = RideRevisionRules.Next(m_RiderRevision, ref m_RideSignature, RideLoopSignature.Of(m_RideScratch));
            ulong order = RideLoopSignature.OrderOf(m_RideScratch);
            if (m_RiderRevision == before)
            {
                m_DiagRideSkips++;
                if (order != m_RideOrder)
                    m_DiagRideReorders++;
            }
            m_RideOrder = order;
            m_RideScratch.Clear();
            m_DiagRideViewMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>A load cleared the loops: the revision moves once, and the first rebuild moves it again.</summary>
        private void ResetRideView()
        {
            m_RiderRevision = unchecked(m_RiderRevision + 1);
            m_RideSignature = RideRevisionRules.Unbuilt;
            m_DiagRideSkips = m_DiagRideReorders = 0;
            m_RideOrder = 0UL;
            m_LoadPoints.Clear();
            m_DiagRideViewMs = 0.0;
        }

        /// <summary>The power / closed gate is live: Game mode, the census armed and built (PollHolds' "ready"). False = every loop runs
        /// (fail open), so the custody debounce must not count a Hold.</summary>
        internal bool RiderGateReady => m_HoldInGame && m_HoldCensus != null && m_HoldCensus.IsArmed && m_HoldCensus.Builds > 0;

        /// <summary>Appends every loop with its carriers (copies). Loops of the current cache only.</summary>
        internal void CopyRideLoops(List<RideLoop> into)
        {
            for (int l = 0; l < m_LoopCache.m_Loops.Count; l++)
            {
                LiftLoopCache.Loop loop = m_LoopCache.m_Loops[l];
                bool open = loop.m_SeamOpen;
                if (open)
                    LiftLoopCache.SetTurn(loop, loop.m_Seam, false);   // the boarding points are the same whether the cabins turn or run through
                var ride = new RideLoop
                {
                    Base = loop.m_BaseStation,
                    Top = loop.m_TopStation,
                    TypeIndex = loop.m_TypeIndex,
                    Shuttle = false,
                    Vehicles = loop.m_Chairs.ToArray(),
                    LengthM = (float)(loop.m_Length * 0.5),
                    SpeedMps = (float)loop.m_NominalMps,
                };
                ride.LoadKnown = TryLoadPoint(loop, false, out ride.LoadPoint, out ride.LoadDir);
                if (ride.TypeIndex >= 0 && ride.TypeIndex < SkiCatalog.Lifts.Count && SkiCatalog.Lifts[ride.TypeIndex].Id == "gondola")
                    ride.TopLoadKnown = TryLoadPoint(loop, true, out ride.TopLoadPoint, out ride.TopLoadDir);   // the ride down
                if (open)
                    LiftLoopCache.SetTurn(loop, loop.m_Seam, true);
                into.Add(ride);
            }
        }

        private const int LoadSamples = 256;
        private readonly LoadPointMemo m_LoadPoints = new LoadPointMemo();   // cleared at every load (ResetRideView)
        private double m_DiagRideViewMs;   // the last rebuild's ride view (NoteRideView: the load points and the hash)

        /// <summary>The load point: the point of the straight up lane nearest the base station (xz), with the travel direction there
        /// (SkiLiftDayRules.FindLoadPoint: LoadSamples even samples, then a fine pass). False without both stations, a loop length or an
        /// up-lane sample. <paramref name="top"/>: the mirror, the point of the down lane nearest the top station.</summary>
        private bool TryLoadPoint(LiftLoopCache.Loop loop, bool top, out float3 point, out float3 dir) => TryLoadPoint(loop, top, out point, out dir, out _);

        /// <summary>TryLoadPoint with the point's loop distance (0 for the mirror at the top).</summary>
        private bool TryLoadPoint(LiftLoopCache.Loop loop, bool top, out float3 point, out float3 dir, out double at)
        {
            at = 0.0;
            point = dir = float3.zero;
            EntityManager em = EntityManager;
            if (!(loop.m_Length > 1.0) || loop.m_Segments.Count == 0 || loop.m_BaseStation == Entity.Null || loop.m_TopStation == Entity.Null ||
                !em.Exists(loop.m_BaseStation) || !em.Exists(loop.m_TopStation) || !em.HasComponent<Transform>(loop.m_BaseStation) ||
                !em.HasComponent<Transform>(loop.m_TopStation))
                return false;
            float3 b = em.GetComponentData<Transform>(loop.m_BaseStation).m_Position;
            float3 t = em.GetComponentData<Transform>(loop.m_TopStation).m_Position;
            // searched again only when the geometry changed
            return top ? m_LoadPoints.FindAtTop(loop, b, t, LoadSamples, out point, out dir) : m_LoadPoints.Find(loop, b, t, LoadSamples, out point, out dir, out at);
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
