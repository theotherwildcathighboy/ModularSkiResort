// LiftCensusSystem, the power prefetch. EntityManager.TryGetComponent of ElectricityConsumer would complete every job that writes it
// (DispatchElectricitySystem and the flow jobs it waits on). A small Burst job reads the consumers of the Complete rows' base stations through a read-only lookup on the system's Dependency,
// every PowerPrefetchEveryFrames frames. The main thread copies the results when the job has finished (IsCompleted: never a wait) and
// ReadLiftPower reads that copy. A station not in the copy yet (a lift built since the last job) is read through EntityManager once (counted,
// DUMP). The guard (hysteresis, pending window, flicker streaks) runs on the main thread on the same values, read a few frames later.
// The job sits in LiftPowerReadBurst, a fallback class: when a game patch resizes ElectricityConsumer, no job runs and every read goes
// through EntityManager (the census itself stays on).

using System.Collections.Generic;
using Colossal.Entities;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using ElectricityConsumer = Game.Buildings.ElectricityConsumer;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftCensusSystem
    {
        /// <summary>Frames between two prefetch jobs (render frames: the census runs in Modification4B, paused too).</summary>
        internal const int PowerPrefetchEveryFrames = 8;

        private struct ConsumerRead
        {
            public bool Has;
            public ElectricityConsumer Consumer;
        }

        private ComponentLookup<ElectricityConsumer> m_ConsumerLookup;
        private NativeArray<Entity> m_PowerAsk;
        private NativeArray<ElectricityConsumer> m_PowerOut;
        private NativeArray<byte> m_PowerHas;
        private int m_PowerAskCount;
        private JobHandle m_PowerJob;
        private bool m_PowerJobLive;
        private long m_PowerPrefetchFrame = long.MinValue / 2;
        private readonly Dictionary<Entity, ConsumerRead> m_ConsumerCache = new Dictionary<Entity, ConsumerRead>();

        /// <summary>DUMP: power reads served by the prefetch copy / read through EntityManager (a station the copy did not hold yet).</summary>
        internal int PowerCachedReads { get; private set; }
        internal int PowerSyncReads { get; private set; }

        private void CreatePowerPrefetch()
        {
            m_ConsumerLookup = GetComponentLookup<ElectricityConsumer>(isReadOnly: true);
        }

        /// <summary>A load or leaving: the job of the old city finishes, the copy is dropped (the next reads go through EntityManager until the
        /// first job of this load has run).</summary>
        private void ResetPowerPrefetch()
        {
            if (m_PowerJobLive)
                m_PowerJob.Complete();
            m_PowerJobLive = false;
            m_ConsumerCache.Clear();
            m_PowerPrefetchFrame = long.MinValue / 2;
            PowerCachedReads = PowerSyncReads = 0;
        }

        private void DisposePowerPrefetch()
        {
            m_PowerJob.Complete();
            m_PowerJobLive = false;
            if (m_PowerAsk.IsCreated)
                m_PowerAsk.Dispose();
            if (m_PowerOut.IsCreated)
                m_PowerOut.Dispose();
            if (m_PowerHas.IsCreated)
                m_PowerHas.Dispose();
        }

        /// <summary>Start of an update: a finished job's results replace the copy. A job still running is left alone (no wait).</summary>
        private void SettlePowerPrefetch()
        {
            if (!m_PowerJobLive || !m_PowerJob.IsCompleted)
                return;
            m_PowerJob.Complete();   // finished: this only releases the handle
            m_PowerJobLive = false;
            m_ConsumerCache.Clear();
            for (int i = 0; i < m_PowerAskCount; i++)
                m_ConsumerCache[m_PowerAsk[i]] = new ConsumerRead { Has = m_PowerHas[i] != 0, Consumer = m_PowerOut[i] };
        }

        /// <summary>End of an update: every PowerPrefetchEveryFrames frames, one job over the Complete rows' base stations.</summary>
        private void SchedulePowerPrefetch()
        {
            if (m_PowerJobLive || m_Frame - m_PowerPrefetchFrame < PowerPrefetchEveryFrames)
                return;
            if (!GameLayoutGuardSystem.BurstOk(nameof(LiftPowerReadBurst)))
                return;   // a game patch resized ElectricityConsumer: TryReadConsumer reads through EntityManager
            var rows = m_Census.Rows;
            int n = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].State == LiftCensus.State.Complete)
                    n++;
            }
            m_PowerPrefetchFrame = m_Frame;
            if (n == 0)
                return;
            if (!m_PowerAsk.IsCreated || m_PowerAsk.Length < n)
            {
                int capacity = n < 16 ? 16 : n * 2;
                if (m_PowerAsk.IsCreated)
                {
                    m_PowerAsk.Dispose();
                    m_PowerOut.Dispose();
                    m_PowerHas.Dispose();
                }
                m_PowerAsk = new NativeArray<Entity>(capacity, Allocator.Persistent);
                m_PowerOut = new NativeArray<ElectricityConsumer>(capacity, Allocator.Persistent);
                m_PowerHas = new NativeArray<byte>(capacity, Allocator.Persistent);
            }
            int k = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].State == LiftCensus.State.Complete)
                    m_PowerAsk[k++] = Ent(rows[r].Base);
            }
            m_PowerAskCount = k;
            m_ConsumerLookup.Update(this);
            m_PowerJob = new LiftPowerReadBurst.ReadConsumersJob
            {
                Stations = m_PowerAsk,
                Consumers = m_ConsumerLookup,
                Count = k,
                Out = m_PowerOut,
                Has = m_PowerHas,
            }.Schedule(Dependency);
            Dependency = m_PowerJob;
            m_PowerJobLive = true;
        }

        /// <summary>The game's electricity flags of a base station (ElectricityConsumerFlags), from the same copy as ReadLiftPower. 0 = no consumer.</summary>
        internal byte ReadLiftPowerFlags(Entity baseStation) =>
            TryReadConsumer(baseStation, out ElectricityConsumer consumer) ? (byte)consumer.m_Flags : (byte)0;

        /// <summary>The station's consumer from the prefetch copy; a station the copy does not hold is read through EntityManager (a sync point,
        /// counted) and asks for the next job at once.</summary>
        private bool TryReadConsumer(Entity baseStation, out ElectricityConsumer consumer)
        {
            if (m_ConsumerCache.TryGetValue(baseStation, out ConsumerRead read))
            {
                PowerCachedReads++;
                consumer = read.Consumer;
                return read.Has;
            }
            PowerSyncReads++;
            m_PowerPrefetchFrame = long.MinValue / 2;
            return EntityManager.TryGetComponent(baseStation, out consumer);   // perf-sync-ok: a station the prefetch has not read yet (a new lift, or no Burst job after a patch)
        }
    }

    /// <summary>The Burst power read of LiftCensusSystem, in a class of its own (not a system): when a game patch resizes
    /// ElectricityConsumer (GameLayoutGuardSystem.BurstOk is false), the census reads the power through EntityManager instead, so the
    /// census, the lift charges and the served rule keep running.</summary>
    internal static class LiftPowerReadBurst
    {
        [BurstCompile]
        internal struct ReadConsumersJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Stations;
            [ReadOnly] public ComponentLookup<ElectricityConsumer> Consumers;
            public int Count;
            public NativeArray<ElectricityConsumer> Out;
            public NativeArray<byte> Has;

            public void Execute()
            {
                for (int i = 0; i < Count; i++)
                {
                    if (Consumers.TryGetComponent(Stations[i], out ElectricityConsumer c))
                    {
                        Out[i] = c;
                        Has[i] = 1;
                    }
                    else
                    {
                        Out[i] = default;
                        Has[i] = 0;
                    }
                }
            }
        }
    }
}
