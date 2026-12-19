// StaffBurst: the Burst read and write of the staff systems (OffSeasonStaffSystem, MountainJobsSystem), in a class of its own (a layout-
// guard fallback owner, not a system). Through EntityManager, a read of WorkProvider, the Employee buffer, Building or the Policy buffer
// completes every simulation job that writes that type (hiring, upkeep, efficiency: 30-140 ms on a 4-core huge city), and a write of
// WorkProvider completes its readers too. Here one job per poll reads the rows on the system's Dependency, and the main thread takes them
// at the system's next update (SystemBase completes the last Dependency before every update; the job finished long before). A write job
// sets m_MaxWorkers (and the hiring grace) in place on Dependency.
// When a game patch resizes one of these structs (GameLayoutGuardSystem.BurstOk is false), the callers read and write through EntityManager
// (the managed path), so off-season staff and the sign jobs keep working.

using Colossal.Entities;
using Game.Buildings;
using Game.Companies;
using Game.Policies;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    /// <summary>The rows of one poll and the writes of one apply, in persistent native arrays (main thread only, never while a job runs:
    /// the owner settles the read before it touches them, and the write job's lists are fresh per apply).</summary>
    internal sealed class StaffRows : System.IDisposable
    {
        private NativeArray<Entity> m_Ask;
        private NativeArray<StaffBurst.Row> m_Out;
        private JobHandle m_Job;

        /// <summary>A read job is in flight (scheduled, not yet taken).</summary>
        public bool Live { get; private set; }

        /// <summary>The rows of the last read, by the index of the list it was given.</summary>
        public int Count { get; private set; }

        public StaffBurst.Row this[int i] => m_Out[i];

        private void Ensure(int n)
        {
            if (m_Ask.IsCreated && m_Ask.Length >= n)
                return;
            int capacity = n < 16 ? 16 : n * 2;
            if (m_Ask.IsCreated)
            {
                m_Ask.Dispose();
                m_Out.Dispose();
            }
            m_Ask = new NativeArray<Entity>(capacity, Allocator.Persistent);
            m_Out = new NativeArray<StaffBurst.Row>(capacity, Allocator.Persistent);
        }

        /// <summary>Schedules the read of <paramref name="buildings"/> after <paramref name="dependency"/>; returns the job handle (the caller
        /// puts it in Dependency). The lookups must be updated this update.</summary>
        public JobHandle Schedule(System.Collections.Generic.List<Entity> buildings, Entity inactivePolicy,
            ComponentLookup<WorkProvider> providers, BufferLookup<Employee> employees, ComponentLookup<Building> buildingData,
            BufferLookup<Policy> policies, JobHandle dependency)
        {
            Ensure(buildings.Count);
            for (int i = 0; i < buildings.Count; i++)
                m_Ask[i] = buildings[i];
            Count = buildings.Count;
            m_Job = new StaffBurst.ReadJob
            {
                Buildings = m_Ask, Count = Count, InactivePolicy = inactivePolicy, Providers = providers, Employees = employees,
                BuildingData = buildingData, Policies = policies, Out = m_Out,
            }.Schedule(dependency);
            Live = true;
            return m_Job;
        }

        /// <summary>The managed read (Burst off after a game patch): the same rows at once, through EntityManager.</summary>
        public void ReadManaged(EntityManager em, System.Collections.Generic.List<Entity> buildings, Entity inactivePolicy)
        {
            Ensure(buildings.Count);
            for (int i = 0; i < buildings.Count; i++)
                m_Out[i] = StaffBurst.ReadManaged(em, buildings[i], inactivePolicy);
            Count = buildings.Count;
            Live = false;
        }

        /// <summary>Takes the rows of the job in flight. The owner calls it at its next update, when SystemBase has already completed the
        /// job (its last Dependency): this Complete only releases the handle.</summary>
        public void Settle()
        {
            if (!Live)
                return;
            m_Job.Complete();   // perf-sync-ok: finished before this update (SystemBase completes the last Dependency first)
            Live = false;
        }

        /// <summary>A load or destroy: the job in flight finishes, its rows are dropped.</summary>
        public void Drop()
        {
            m_Job.Complete();   // perf-sync-ok: load or destroy only
            Live = false;
            Count = 0;
        }

        public void Dispose()
        {
            Drop();
            if (m_Ask.IsCreated)
            {
                m_Ask.Dispose();
                m_Out.Dispose();
            }
        }

        /// <summary>Schedules <paramref name="writes"/> in a WriteJob after <paramref name="dependency"/> (the list is copied into a TempJob
        /// array that the job frees), or writes them through EntityManager when <paramref name="burst"/> is false.</summary>
        public static JobHandle ScheduleWrites(System.Collections.Generic.List<StaffBurst.Write> writes, bool burst, EntityManager em,
            ComponentLookup<WorkProvider> providersRW, JobHandle dependency)
        {
            if (writes.Count == 0)
                return dependency;
            if (!burst)
            {
                for (int i = 0; i < writes.Count; i++)
                    StaffBurst.WriteManaged(em, writes[i]);
                return dependency;
            }
            var array = new NativeArray<StaffBurst.Write>(writes.Count, Allocator.TempJob);
            for (int i = 0; i < writes.Count; i++)
                array[i] = writes[i];
            JobHandle job = new StaffBurst.WriteJob { Writes = array, Count = writes.Count, Providers = providersRW }.Schedule(dependency);
            array.Dispose(job);
            return job;
        }
    }

    internal static class StaffBurst
    {
        /// <summary>One building's staff state, as the read job saw it.</summary>
        internal struct Row
        {
            public WorkProvider Provider;
            public int Staff;               // Employee entries, 0 without the buffer
            public byte HasProvider;
            public byte Inactive;           // Building.m_OptionMask has BuildingOption.Inactive
            public byte ClosedByResort;     // the Inactive policy entry carries OffSeasonRules.CloseMarker (OffSeasonRules.ClosedByResort)
        }

        /// <summary>One m_MaxWorkers write. SetCooldown: also m_EfficiencyCooldown = Cooldown (vanilla's hiring grace on a raise).</summary>
        internal struct Write
        {
            public Entity Building;
            public int Target;
            public short Cooldown;
            public byte SetCooldown;
        }

        /// <summary>The managed twin of ReadJob (the fallback after a game patch, and the parity reference).</summary>
        internal static Row ReadManaged(EntityManager em, Entity b, Entity inactivePolicy)
        {
            Row row = default;
            if (b == Entity.Null || !em.Exists(b))
                return row;
            if (em.TryGetComponent(b, out WorkProvider wp))   // perf-sync-ok: the layout-guard fallback only (Burst off after a game patch)
            {
                row.HasProvider = 1;
                row.Provider = wp;
            }
            if (em.HasBuffer<Employee>(b))
                row.Staff = em.GetBuffer<Employee>(b, isReadOnly: true).Length;   // perf-sync-ok: the layout-guard fallback only
            if (em.TryGetComponent(b, out Building building))                      // perf-sync-ok: the layout-guard fallback only
                row.Inactive = (byte)((building.m_OptionMask & (1u << (int)BuildingOption.Inactive)) != 0 ? 1 : 0);
            if (inactivePolicy != Entity.Null && em.HasBuffer<Policy>(b))
                row.ClosedByResort = ClosedIn(em.GetBuffer<Policy>(b, isReadOnly: true), inactivePolicy);   // perf-sync-ok: the layout-guard fallback only
            return row;
        }

        /// <summary>The managed twin of WriteJob.</summary>
        internal static void WriteManaged(EntityManager em, in Write w)
        {
            if (!em.TryGetComponent(w.Building, out WorkProvider wp))   // perf-sync-ok: the layout-guard fallback only
                return;
            wp.m_MaxWorkers = w.Target;
            if (w.SetCooldown != 0)
                wp.m_EfficiencyCooldown = w.Cooldown;
            em.SetComponentData(w.Building, wp);                        // perf-sync-ok: the layout-guard fallback only
        }

        private static byte ClosedIn(DynamicBuffer<Policy> policies, Entity inactivePolicy)
        {
            for (int i = 0; i < policies.Length; i++)
            {
                Policy p = policies[i];
                if (p.m_Policy == inactivePolicy)
                    return (byte)((p.m_Flags & PolicyFlags.Active) != 0 && p.m_Adjustment == OffSeasonRules.CloseMarker ? 1 : 0);
            }
            return 0;
        }

        /// <summary>Reads Buildings[0, Count) into Out (Entity.Null or a gone entity: a default row).</summary>
        [BurstCompile]
        internal struct ReadJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Buildings;
            public int Count;
            public Entity InactivePolicy;
            [ReadOnly] public ComponentLookup<WorkProvider> Providers;
            [ReadOnly] public BufferLookup<Employee> Employees;
            [ReadOnly] public ComponentLookup<Building> BuildingData;
            [ReadOnly] public BufferLookup<Policy> Policies;
            public NativeArray<Row> Out;

            public void Execute()
            {
                for (int i = 0; i < Count; i++)
                {
                    Entity b = Buildings[i];
                    Row row = default;
                    if (b != Entity.Null)
                    {
                        if (Providers.TryGetComponent(b, out WorkProvider wp))
                        {
                            row.HasProvider = 1;
                            row.Provider = wp;
                        }
                        if (Employees.TryGetBuffer(b, out DynamicBuffer<Employee> staff))
                            row.Staff = staff.Length;
                        if (BuildingData.TryGetComponent(b, out Building building))
                            row.Inactive = (byte)((building.m_OptionMask & (1u << (int)BuildingOption.Inactive)) != 0 ? 1 : 0);
                        if (InactivePolicy != Entity.Null && Policies.TryGetBuffer(b, out DynamicBuffer<Policy> policies))
                            row.ClosedByResort = ClosedIn(policies, InactivePolicy);
                    }
                    Out[i] = row;
                }
            }
        }

        /// <summary>Sets m_MaxWorkers (and the grace) of Writes[0, Count) in place. A building without WorkProvider is skipped.</summary>
        [BurstCompile]
        internal struct WriteJob : IJob
        {
            [ReadOnly] public NativeArray<Write> Writes;
            public int Count;
            public ComponentLookup<WorkProvider> Providers;

            public void Execute()
            {
                for (int i = 0; i < Count; i++)
                {
                    Write w = Writes[i];
                    if (!Providers.TryGetComponent(w.Building, out WorkProvider wp))
                        continue;
                    wp.m_MaxWorkers = w.Target;
                    if (w.SetCooldown != 0)
                        wp.m_EfficiencyCooldown = w.Cooldown;
                    Providers[w.Building] = wp;
                }
            }
        }
    }
}
