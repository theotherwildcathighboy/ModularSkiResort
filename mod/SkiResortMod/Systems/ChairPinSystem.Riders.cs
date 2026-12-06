// The custody core's read view of the chair loops (1.1 L1, SkiRiderSystem). Read-only: the loops' stations, their carriers and the hold
// gate of the last poll. SkiRiderSystem copies the carrier lists only when RiderRebuilds changes (a rebuild can respawn the whole fleet
// with the same count: a reconnect, ChairPinSystem.cs:140), and reads the gate every hold poll. r14: RiderRebuilds moves only when the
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
        /// every load. r14: it was the rebuild count, so every watchdog pass (WatchdogIntervalFrames) moved SkiRiderSystem.LiftsRevision and
        /// each of its readers redid its work. A change means the carrier lists changed.</summary>
        internal int RiderRebuilds => m_RiderRevision;

        private int m_RiderRevision;
        private ulong m_RideSignature = RideRevisionRules.Unbuilt;
        private int m_DiagRideSkips;   // rebuilds this load that handed out the same ride view (no revision move)
        private int m_DiagRideReorders;   // r15: of those, rebuilds whose lists came in another order (the slot 9 FAIL 1 cause)
        private ulong m_RideOrder;        // r15, diagnostics: the list-order hash of the last rebuild
        private readonly List<RideLoop> m_RideScratch = new List<RideLoop>();

        /// <summary>r14: after BuildLoopCache: the revision moves only when the ride view changed. r15: the signature is order-free; a
        /// rebuild that only reordered the carriers or loops counts in reorderedRideView (dev dump).</summary>
        private void NoteRideView()
        {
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
        }

        /// <summary>r14: a load cleared the loops: the revision moves once, and the first rebuild moves it again.</summary>
        private void ResetRideView()
        {
            m_RiderRevision = unchecked(m_RiderRevision + 1);
            m_RideSignature = RideRevisionRules.Unbuilt;
            m_DiagRideSkips = m_DiagRideReorders = 0;
            m_RideOrder = 0UL;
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
                var ride = new RideLoop
                {
                    Base = loop.m_BaseStation,
                    Top = loop.m_TopStation,
                    TypeIndex = loop.m_TypeIndex,
                    Shuttle = false,
                    Vehicles = loop.m_Chairs.ToArray(),
                    LengthM = (float)(loop.m_Length * 0.5),
                };
                ride.LoadKnown = TryLoadPoint(loop, out ride.LoadPoint, out ride.LoadDir);
                into.Add(ride);
            }
        }

        private const int LoadSamples = 256;

        /// <summary>(L2) The load point: of LoadSamples points along the loop, the one nearest the base station (xz) where the carriers
        /// travel toward the top (the up side), with the travel direction there. False without both stations or a loop length.</summary>
        private bool TryLoadPoint(LiftLoopCache.Loop loop, out float3 point, out float3 dir)
        {
            point = dir = float3.zero;
            EntityManager em = EntityManager;
            if (!(loop.m_Length > 1.0) || loop.m_Segments.Count == 0 || loop.m_BaseStation == Entity.Null || loop.m_TopStation == Entity.Null ||
                !em.Exists(loop.m_BaseStation) || !em.Exists(loop.m_TopStation) || !em.HasComponent<Transform>(loop.m_BaseStation) ||
                !em.HasComponent<Transform>(loop.m_TopStation))
                return false;
            float3 b = em.GetComponentData<Transform>(loop.m_BaseStation).m_Position;
            float3 t = em.GetComponentData<Transform>(loop.m_TopStation).m_Position;
            float2 up = math.normalizesafe(t.xz - b.xz);
            float best = float.MaxValue;
            for (int i = 0; i < LoadSamples; i++)
            {
                LiftLoopCache.Sample(loop, loop.m_Length * i / LoadSamples, out float3 p, out float3 tan);
                if (math.dot(tan.xz, up) <= 0f)
                    continue;
                float d = math.distancesq(p.xz, b.xz);
                if (d < best)
                {
                    best = d;
                    point = p;
                    dir = tan;
                }
            }
            return best < float.MaxValue;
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
