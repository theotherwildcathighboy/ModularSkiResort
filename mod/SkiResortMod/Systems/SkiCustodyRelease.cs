// SkiCustodyRelease - the one walker reset every custody release runs (1.1 L1, W14 round 2; docs/PIPELINE.md "Code mod: citizens in
// custody"; gate CUSTODYRESET in tools/check-custody.js: a method that takes CurrentVehicle off a creature calls ResetWalker).
//
// A seat leaves the walker state stale. Vanilla's ride release resets it before its pathfind (AmusementRideReleaseUtils.QueuePathfind
// :252-266, decompile 1.7.0f1, clears Failed / Obsolete / DivertObsolete). Ours sets PathOwner = Obsolete only (no Failed, no Stuck,
// no Pending), the element index 0, the old PathElement buffer empty and the Blocker default. Hypothesis H1 (L1-REPORT section 9): a
// seated rider keeps its walking Blocker, StuckMovingObjectSystem (:66-170) can set PathFlags.Stuck on it while it sits,
// HumanNavigationSystem (:621-636) only ORs Obsolete in on release, and ResidentAISystem.TickWalking (:1430-1435) then deletes the
// creature as a StuckLoop. The trip (Target, TravelPurpose) is kept: ResidentAISystem finds a new path to the rider's Target.
//
// Two forms: main thread (EntityManager: SkiRiderSystem, S1a / L2 hand-backs) and a command buffer for a Burst job (SkiCustodyHeal).

using Game.Pathfind;
using Game.Vehicles;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public static class SkiCustodyRelease
    {
        /// <summary>The Resident flags a seat clears (gate SEAT in tools/check-custody.js; WAVE1-MERGE 5.8). Disembarking is the one that
        /// matters: a walker that just left a car or bus keeps it until its first walking tick (ResidentAISystem.TickWalking :1418-1420,
        /// decompile 1.7.0f1), and vanilla's TickInVehicle (:1302-1305) walks a rider that has it out of whatever vehicle it sits in, ours
        /// included, behind custody's back (wave 1: day skiers arrive by car next to the lodge).</summary>
        public const Game.Creatures.ResidentFlags SeatClearFlags = Game.Creatures.ResidentFlags.WaitingTransport | Game.Creatures.ResidentFlags.Arrived |
            Game.Creatures.ResidentFlags.Hangaround | Game.Creatures.ResidentFlags.Disembarking;

        /// <summary>The released walker's PathOwner: Obsolete only, element index 0.</summary>
        public static PathOwner ResetPath(PathOwner po)
        {
            po.m_State = PathFlags.Obsolete;
            po.m_ElementIndex = 0;
            return po;
        }

        /// <summary>Main thread: resets the walker state of creature <paramref name="c"/> (PathOwner, path, Blocker).</summary>
        public static void ResetWalker(EntityManager em, Entity c)
        {
            if (em.HasComponent<PathOwner>(c))
                em.SetComponentData(c, ResetPath(em.GetComponentData<PathOwner>(c)));
            if (em.HasBuffer<PathElement>(c))
                em.GetBuffer<PathElement>(c).Clear();
            if (em.HasComponent<Blocker>(c))
                em.SetComponentData(c, default(Blocker));
        }

        /// <summary>Command buffer form for a job: the same reset, from the job's lookups.</summary>
        public static void ResetWalker(EntityCommandBuffer cb, Entity c, ComponentLookup<PathOwner> pathOwners, BufferLookup<PathElement> paths,
            ComponentLookup<Blocker> blockers)
        {
            if (pathOwners.TryGetComponent(c, out PathOwner po))
                cb.SetComponent(c, ResetPath(po));
            if (paths.HasBuffer(c))
                cb.SetBuffer<PathElement>(c);   // a new, empty buffer
            if (blockers.HasComponent(c))
                cb.SetComponent(c, default(Blocker));
        }
    }
}
