// SkiRiderSystem.TakeWarm (r88, the r87 check): the archetypes the intercept's take moves a walker through are made on the loading screen,
// so the first take of the process does not make them on a game frame.
// Why (logs of r87, docs research field 2026-12-10):
//   - the first family take of the process: "Riders [cost] spike 6.55 ms: ... intercept 6.54 ... 1 family take(s) (6.52 ms, slowest
//     6.52), boardings 3 (1.52 ms)", with the day warm ready (the code was compiled). No family take of a later load in the same process
//     spiked. Only a per-process cost that is not code explains it: an archetype is made the first time an entity moves to a component
//     set the world never had, and Unity.Entities matches each new archetype against every entity query of the world (the r86 finding
//     behind Board's two changes, SkiRiderSystem.cs Board).
//   - a family member passes through up to five sets (SkiCarrierRules.TakeArchetypeChain): out of its group (DissolveGroup), the grounded
//     set off and the seat set on (Board, two changes), hidden (Hide), the update tags off again (the frame's cleanup).
// What, at each Game-mode load (OnGameLoadingComplete, the loading screen; no game frame): the distinct archetypes of the walking resident
// creatures of the save, and for each the sets of its chain made with EntityManager.CreateArchetype (the r84 LiveGearArchetype pattern,
// SkiCarrierSystem.cs). A set the world has already is returned as it is (no cost but the lookup). Nothing is written to any entity.
// One "Riders [take warm]" line with the numbers. A walker of an archetype first seen after the load still pays its own new sets.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private EntityQuery m_TakeWalkers;

        /// <summary>The walking resident creatures (the intercept's walkers: on a lane, no vehicle, not hidden).</summary>
        private void CreateTakeWarmQuery()
        {
            m_TakeWalkers = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<HumanCurrentLane>() },
                None = new[] { ComponentType.ReadOnly<CurrentVehicle>(), ComponentType.ReadOnly<Unspawned>(), ComponentType.ReadOnly<Deleted>(),
                               ComponentType.ReadOnly<Temp>() },
            });
        }

        /// <summary>At a Game-mode load: every set of the take's chain for each walker archetype of the save, made now. Never throws (a
        /// failure leaves the first take to make its sets, as before r88).</summary>
        private void WarmTakeArchetypes()
        {
            long t0 = Stopwatch.GetTimestamp();
            int walkerArchetypes = 0, asked = 0, before = -1, after = -1;
            string stop = null;
            try
            {
                MethodInfo create = SkiCarrierSystem.NativeArchetypeOverload();
                if (create == null)
                {
                    stop = "EntityManager.CreateArchetype(NativeArray<ComponentType>) not found";
                }
                else
                {
                    EntityManager em = EntityManager;
                    before = ArchetypeCount(em);
                    var distinct = new List<EntityArchetype>();
                    using (NativeArray<ArchetypeChunk> chunks = m_TakeWalkers.ToArchetypeChunkArray(Allocator.Temp))
                        foreach (ArchetypeChunk chunk in chunks)
                            if (!distinct.Contains(chunk.Archetype))
                                distinct.Add(chunk.Archetype);
                    walkerArchetypes = distinct.Count;
                    ComponentType groupMember = ComponentType.ReadWrite<GroupMember>();
                    ComponentType hidden = ComponentType.ReadWrite<Unspawned>();
                    ComponentType[] cleared = { ComponentType.ReadWrite<Updated>(), ComponentType.ReadWrite<BatchesUpdated>() };
                    foreach (EntityArchetype a in distinct)
                    {
                        var own = new List<ComponentType>();
                        using (NativeArray<ComponentType> types = a.GetComponentTypes(Allocator.Temp))
                            foreach (ComponentType t in types)
                                own.Add(t);
                        List<List<ComponentType>> chain = SkiCarrierRules.TakeArchetypeChain(own, t => t.TypeIndex, groupMember, m_GroundedTypes,
                                                                                             m_SeatTypes, hidden, cleared);
                        foreach (List<ComponentType> set in chain)
                        {
                            using (var native = new NativeArray<ComponentType>(set.ToArray(), Allocator.Temp))
                                create.Invoke(em, new object[] { native });
                            asked++;
                        }
                    }
                    after = ArchetypeCount(em);
                }
            }
            catch (Exception e)
            {
                stop = $"{e.GetType().Name}: {e.Message}";
            }
            double ms = SkiWaitProbe.Ms(t0);
            string made = before >= 0 && after >= 0 ? (after - before).ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown";
            Mod.Log.Info(FormattableString.Invariant(
                $"Riders [take warm]: {walkerArchetypes} walker archetype(s) in the save, {asked} archetype(s) of the take asked, {made} new in the ") +
                FormattableString.Invariant($"world (the rest made at an earlier load of this game run), {ms:F2} ms on the loading screen") +
                (stop != null ? $"; stopped: {stop} (the first take makes its own archetypes)" : ""));
        }

        /// <summary>The world's archetype count (EntityManager.GetAllArchetypes), -1 when it cannot be read.</summary>
        private static int ArchetypeCount(EntityManager em)
        {
            try
            {
                using (var all = new NativeList<EntityArchetype>(Allocator.Temp))
                {
                    em.GetAllArchetypes(all);
                    return all.Length;
                }
            }
            catch (Exception)
            {
                return -1;
            }
        }
    }
}
