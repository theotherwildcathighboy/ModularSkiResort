// StaffBurst: the Burst read and write of OffSeasonStaffSystem and MountainJobsSystem, in a class of its own (a layout-guard fallback
// owner). One job per poll reads WorkProvider, Employee, Building and Policy on the system's Dependency; the main thread takes the rows at
// the next update. A write job sets m_MaxWorkers on Dependency. When the layout guard trips, the callers use EntityManager instead.
// Why: EngineNotes/OffSeasonStaffSystem.md, "Waits".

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

    /// <summary>The closes and opens of one apply: StaffBurst.CloseJob reads each building's own state once more, sends vanilla's policy event
    /// when it still asks for the same, and the owner takes the answers at its next update.</summary>
    internal sealed class StaffCloses : System.IDisposable
    {
        private NativeArray<StaffBurst.CloseAsk> m_Asks;
        private NativeArray<StaffBurst.CloseAnswer> m_Answers;
        private JobHandle m_Job;

        /// <summary>The answers that wait to be taken.</summary>
        public int Count { get; private set; }

        /// <summary>Schedules the asks after <paramref name="dependency"/>. The caller gives the handle to Dependency and to the barrier that made
        /// <paramref name="commands"/>.</summary>
        public JobHandle Schedule(System.Collections.Generic.List<StaffBurst.CloseAsk> asks, Entity inactivePolicy, EntityArchetype policyEvent,
            EntityCommandBuffer commands, ComponentLookup<Building> buildings, BufferLookup<Policy> policies, JobHandle dependency)
        {
            Drop();
            Count = asks.Count;
            m_Asks = new NativeArray<StaffBurst.CloseAsk>(Count, Allocator.Persistent);
            m_Answers = new NativeArray<StaffBurst.CloseAnswer>(Count, Allocator.Persistent);
            for (int i = 0; i < Count; i++)
                m_Asks[i] = asks[i];
            m_Job = new StaffBurst.CloseJob
            {
                Asks = m_Asks, InactivePolicy = inactivePolicy, PolicyEvent = policyEvent, Commands = commands, BuildingData = buildings,
                Policies = policies, Answers = m_Answers,
            }.Schedule(dependency);
            return m_Job;
        }

        /// <summary>The job's answers into <paramref name="into"/>. The owner calls it at its next update, when the job has finished.</summary>
        public void Take(System.Collections.Generic.List<StaffBurst.CloseAnswer> into)
        {
            into.Clear();
            m_Job.Complete();   // perf-sync-ok: finished before this update (SystemBase completes the last Dependency first)
            for (int i = 0; i < Count; i++)
                into.Add(m_Answers[i]);
            Drop();
        }

        /// <summary>A load or destroy: the job in flight finishes, its answers are dropped.</summary>
        public void Drop()
        {
            m_Job.Complete();   // perf-sync-ok: a load, a destroy, or a job that has been taken
            Count = 0;
            if (!m_Asks.IsCreated)
                return;
            m_Asks.Dispose();
            m_Answers.Dispose();
        }

        public void Dispose() => Drop();
    }

    internal static class StaffBurst
    {
        /// <summary>One building to close or open. Allowed: the states that ask for it (OffSeasonRules.StatesFor).</summary>
        internal struct CloseAsk
        {
            public Entity Building;
            public byte Allowed;
            public byte Close;
        }

        internal struct CloseAnswer
        {
            public byte Sent;             // the policy event is on its way
            public byte ClosedByResort;   // as the job read it
        }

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

        /// <summary>Reads each building's Inactive bit and policy entry, and sends the info panel's policy event when that state is allowed.</summary>
        [BurstCompile]
        internal struct CloseJob : IJob
        {
            [ReadOnly] public NativeArray<CloseAsk> Asks;
            public Entity InactivePolicy;
            public EntityArchetype PolicyEvent;
            public EntityCommandBuffer Commands;
            [ReadOnly] public ComponentLookup<Building> BuildingData;
            [ReadOnly] public BufferLookup<Policy> Policies;
            public NativeArray<CloseAnswer> Answers;

            public void Execute()
            {
                for (int i = 0; i < Asks.Length; i++)
                {
                    CloseAsk ask = Asks[i];
                    bool inactive = BuildingData.TryGetComponent(ask.Building, out Building building) &&
                                    (building.m_OptionMask & (1u << (int)BuildingOption.Inactive)) != 0;
                    byte ours = Policies.TryGetBuffer(ask.Building, out DynamicBuffer<Policy> policies) ? ClosedIn(policies, InactivePolicy) : (byte)0;
                    bool sent = (ask.Allowed & OffSeasonRules.StateBit(inactive, ours != 0)) != 0;
                    if (sent)
                    {
                        Entity e = Commands.CreateEntity(PolicyEvent);
                        Commands.SetComponent(e, new Modify(ask.Building, InactivePolicy, ask.Close != 0, ask.Close != 0 ? OffSeasonRules.CloseMarker : 0f));
                    }
                    Answers[i] = new CloseAnswer { Sent = (byte)(sent ? 1 : 0), ClosedByResort = ours };
                }
            }
        }

        /// <summary>A building without workplaces: the three staffing factors read 1, as vanilla writes them for 0 workplaces.</summary>
        internal static void ClearStaffFactors(DynamicBuffer<Efficiency> factors)
        {
            BuildingUtils.SetEfficiencyFactor(factors, EfficiencyFactor.NotEnoughEmployees, 1f);
            BuildingUtils.SetEfficiencyFactor(factors, EfficiencyFactor.SickEmployees, 1f);
            BuildingUtils.SetEfficiencyFactor(factors, EfficiencyFactor.EmployeeHappiness, 1f);
        }

        /// <summary>ClearStaffFactors on one building.</summary>
        [BurstCompile]
        internal struct FactorJob : IJob
        {
            public Entity Building;
            public BufferLookup<Efficiency> Factors;

            public void Execute()
            {
                if (Factors.TryGetBuffer(Building, out DynamicBuffer<Efficiency> factors))
                    ClearStaffFactors(factors);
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
