// SkiResortAttractivenessSystem, the read prefetch (r238). The state poll (every 256 frames) and the recompute read three component
// types that vanilla simulation jobs write every frame:
//   - Efficiency (the signs' and top-level lodges' buffers: ~25 vanilla systems write it, WorkProviderSystem, the dispatch systems, ...),
//   - Building (option mask and road edge of the top-level buildings: StreetLightSystem, BuildingUpkeepSystem, RentAdjustSystem, ...),
//   - AttractivenessProvider (CheckDamping with Tourism Overhaul: vanilla AttractionSystem writes it right before us).
// Through EntityManager each read completed those jobs on the main thread: the poll's 10 ms mean and the recompute's 30-139 ms single
// updates on a 4-core huge city. Now one Burst job per tick reads every entity the poll and the recompute asked for, through read-only
// lookups on the system's Dependency. The next tick copies its results when the job has finished (IsCompleted: never a wait), and
// the reads go to that copy. The values are the same ones, read one tick (16 sim frames) earlier. An entity the copy does not hold yet
// (a sign or lodge placed since) is read the old way once (counted: DUMP "prefetch").
// The job is scheduled at the START of the update, before WriteProvidersJob: CheckDamping sees what Tourism Overhaul left, not our write.

using System.Collections.Generic;
using Colossal.Entities;
using Game.Buildings;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortAttractivenessSystem
    {
        /// <summary>Ticks an entity stays in the ask list after its last read (the poll reads every 16 ticks, the backstop every 256).</summary>
        private const int PrefetchKeepTicks = 300;

        [BurstCompile]
        private struct PrefetchJob : IJob
        {
            [ReadOnly] public NativeList<Entity> Ask;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public BufferLookup<Efficiency> Efficiencies;
            [ReadOnly] public ComponentLookup<AttractivenessProvider> Providers;
            public NativeList<Building> OutBuilding;
            public NativeList<int2> OutRange;      // start, count into OutFactors; count -1 = no Efficiency buffer
            public NativeList<Efficiency> OutFactors;
            public NativeList<int> OutProvider;     // int.MinValue = no provider
            public NativeList<byte> OutHasBuilding;

            public void Execute()
            {
                OutBuilding.Clear();
                OutRange.Clear();
                OutFactors.Clear();
                OutProvider.Clear();
                OutHasBuilding.Clear();
                for (int i = 0; i < Ask.Length; i++)
                {
                    Entity e = Ask[i];
                    bool hasBuilding = Buildings.TryGetComponent(e, out Building b);
                    OutBuilding.Add(b);
                    OutHasBuilding.Add(hasBuilding ? (byte)1 : (byte)0);
                    if (Efficiencies.TryGetBuffer(e, out DynamicBuffer<Efficiency> f))
                    {
                        OutRange.Add(new int2(OutFactors.Length, f.Length));
                        for (int k = 0; k < f.Length; k++)
                            OutFactors.Add(f[k]);
                    }
                    else
                        OutRange.Add(new int2(0, -1));
                    OutProvider.Add(Providers.TryGetComponent(e, out AttractivenessProvider p) ? p.m_Attractiveness : int.MinValue);
                }
            }
        }

        private struct PrefetchRow
        {
            public bool HasBuilding;
            public Building Building;
            public int FactorStart, FactorCount;   // FactorCount -1 = no buffer
            public int Provider;                   // int.MinValue = none
        }

        // Our buildings' PrefabRef through a read-only lookup: no job writes theirs, but CountVehicleDataSystem and others declare PrefabRef
        // read-write, so EntityManager would wait for their jobs.
        private ComponentLookup<Game.Prefabs.PrefabRef> m_PrefabRO;
        private ComponentLookup<Building> m_PrefetchBuildings;
        private BufferLookup<Efficiency> m_PrefetchEfficiencies;
        private ComponentLookup<AttractivenessProvider> m_PrefetchProviders;
        private NativeList<Entity> m_PrefetchAsk;
        private NativeList<Building> m_PrefetchOutBuilding;
        private NativeList<int2> m_PrefetchOutRange;
        private NativeList<Efficiency> m_PrefetchOutFactors;
        private NativeList<int> m_PrefetchOutProvider;
        private NativeList<byte> m_PrefetchOutHasBuilding;
        private JobHandle m_PrefetchJob;
        private bool m_PrefetchLive;

        private readonly Dictionary<Entity, PrefetchRow> m_PrefetchRows = new Dictionary<Entity, PrefetchRow>();
        private readonly List<Efficiency> m_PrefetchFactors = new List<Efficiency>(64);
        private readonly Dictionary<Entity, int> m_PrefetchWanted = new Dictionary<Entity, int>();   // entity → tick of its last read
        private readonly List<Entity> m_PrefetchExpired = new List<Entity>();
        private readonly List<Efficiency> m_FactorScratch = new List<Efficiency>(16);

        /// <summary>DUMP: reads served by the prefetch copy / through EntityManager (an entity the copy did not hold yet).</summary>
        internal int PrefetchHits { get; private set; }
        internal int PrefetchMisses { get; private set; }

        private void CreatePrefetch()
        {
            m_PrefetchBuildings = GetComponentLookup<Building>(isReadOnly: true);
            m_PrefetchEfficiencies = GetBufferLookup<Efficiency>(isReadOnly: true);
            m_PrefetchProviders = GetComponentLookup<AttractivenessProvider>(isReadOnly: true);
            m_PrefetchAsk = new NativeList<Entity>(32, Allocator.Persistent);
            m_PrefetchOutBuilding = new NativeList<Building>(32, Allocator.Persistent);
            m_PrefetchOutRange = new NativeList<int2>(32, Allocator.Persistent);
            m_PrefetchOutFactors = new NativeList<Efficiency>(256, Allocator.Persistent);
            m_PrefetchOutProvider = new NativeList<int>(32, Allocator.Persistent);
            m_PrefetchOutHasBuilding = new NativeList<byte>(32, Allocator.Persistent);
        }

        private void ResetPrefetch()
        {
            m_PrefetchJob.Complete();   // perf-sync-ok: on load only, our own read job (it waits for nothing else)
            m_PrefetchLive = false;
            m_PrefetchRows.Clear();
            m_PrefetchFactors.Clear();
            m_PrefetchWanted.Clear();
            PrefetchHits = PrefetchMisses = 0;
        }

        private void DisposePrefetch()
        {
            m_PrefetchJob.Complete();   // perf-sync-ok: on destroy only, before the lists are freed
            m_PrefetchLive = false;
            if (m_PrefetchAsk.IsCreated)
            {
                m_PrefetchAsk.Dispose();
                m_PrefetchOutBuilding.Dispose();
                m_PrefetchOutRange.Dispose();
                m_PrefetchOutFactors.Dispose();
                m_PrefetchOutProvider.Dispose();
                m_PrefetchOutHasBuilding.Dispose();
            }
        }

        /// <summary>Start of a tick: a finished job's results become the copy, then the next job is scheduled over every entity read in the last
        /// PrefetchKeepTicks ticks. A job still running is left alone and no new one is scheduled (the copy stays one tick older).</summary>
        private void StepPrefetch()
        {
            if (m_PrefetchLive)
            {
                if (!m_PrefetchJob.IsCompleted)
                    return;
                m_PrefetchJob.Complete();   // perf-sync-ok: the job is finished (IsCompleted), this only releases the handle
                m_PrefetchLive = false;
                m_PrefetchRows.Clear();
                m_PrefetchFactors.Clear();
                for (int k = 0; k < m_PrefetchOutFactors.Length; k++)
                    m_PrefetchFactors.Add(m_PrefetchOutFactors[k]);
                for (int i = 0; i < m_PrefetchAsk.Length; i++)
                {
                    int2 range = m_PrefetchOutRange[i];
                    m_PrefetchRows[m_PrefetchAsk[i]] = new PrefetchRow
                    {
                        HasBuilding = m_PrefetchOutHasBuilding[i] != 0,
                        Building = m_PrefetchOutBuilding[i],
                        FactorStart = range.x,
                        FactorCount = range.y,
                        Provider = m_PrefetchOutProvider[i],
                    };
                }
            }

            m_PrefetchExpired.Clear();
            m_PrefetchAsk.Clear();
            foreach (KeyValuePair<Entity, int> pair in m_PrefetchWanted)
            {
                if (m_Tick - pair.Value > PrefetchKeepTicks || !EntityManager.Exists(pair.Key))
                    m_PrefetchExpired.Add(pair.Key);
                else
                    m_PrefetchAsk.Add(pair.Key);
            }
            for (int i = 0; i < m_PrefetchExpired.Count; i++)
                m_PrefetchWanted.Remove(m_PrefetchExpired[i]);
            if (m_PrefetchAsk.Length == 0)
                return;
            m_PrefetchBuildings.Update(this);
            m_PrefetchEfficiencies.Update(this);
            m_PrefetchProviders.Update(this);
            m_PrefetchJob = new PrefetchJob
            {
                Ask = m_PrefetchAsk,
                Buildings = m_PrefetchBuildings,
                Efficiencies = m_PrefetchEfficiencies,
                Providers = m_PrefetchProviders,
                OutBuilding = m_PrefetchOutBuilding,
                OutRange = m_PrefetchOutRange,
                OutFactors = m_PrefetchOutFactors,
                OutProvider = m_PrefetchOutProvider,
                OutHasBuilding = m_PrefetchOutHasBuilding,
            }.Schedule(Dependency);
            Dependency = m_PrefetchJob;
            m_PrefetchLive = true;
        }

        private bool TryPrefetchRow(Entity e, out PrefetchRow row)
        {
            m_PrefetchWanted[e] = m_Tick;
            if (m_PrefetchRows.TryGetValue(e, out row))
            {
                PrefetchHits++;
                return true;
            }
            PrefetchMisses++;
            return false;
        }

        /// <summary>The entity's Building, from the copy (or EntityManager once for an entity the copy does not hold yet).</summary>
        private bool ReadBuilding(Entity e, out Building data)
        {
            if (TryPrefetchRow(e, out PrefetchRow row))
            {
                data = row.Building;
                return row.HasBuilding;
            }
            return EntityManager.TryGetComponent(e, out data);   // perf-sync-ok: an entity the prefetch has not read yet (placed since the last tick), once
        }

        /// <summary>The entity's Efficiency factors into <paramref name="into"/> (cleared first). False when it has no Efficiency buffer.</summary>
        private bool ReadFactors(Entity e, List<Efficiency> into)
        {
            into.Clear();
            if (TryPrefetchRow(e, out PrefetchRow row))
            {
                if (row.FactorCount < 0)
                    return false;
                for (int k = 0; k < row.FactorCount; k++)
                    into.Add(m_PrefetchFactors[row.FactorStart + k]);
                return true;
            }
            if (!EntityManager.TryGetBuffer(e, isReadOnly: true, out DynamicBuffer<Efficiency> factors))   // perf-sync-ok: an entity the prefetch has not read yet, once
                return false;
            for (int k = 0; k < factors.Length; k++)
                into.Add(factors[k]);
            return true;
        }

        /// <summary>The entity's AttractivenessProvider value as the last tick's job read it (before our write). False without a provider.</summary>
        private bool ReadProvider(Entity e, out int value)
        {
            if (TryPrefetchRow(e, out PrefetchRow row))
            {
                value = row.Provider;
                return row.Provider != int.MinValue;
            }
            bool has = EntityManager.TryGetComponent(e, out AttractivenessProvider p);   // perf-sync-ok: an entity the prefetch has not read yet, once
            value = has ? p.m_Attractiveness : 0;
            return has;
        }
    }
}
