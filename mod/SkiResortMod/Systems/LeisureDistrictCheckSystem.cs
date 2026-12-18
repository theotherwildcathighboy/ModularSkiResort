// Park district "do no harm" check. Every 256 sim frames, Game mode only, it counts the city's vanilla
// LeisureDistrict entities (the Park District of the Park Adventures DLC, or another mod's). Behavior keys on that PRESENCE alone, never
// on DLC ownership (no PlatformManager read: the code that runs is base game, DLC is content only). With none, the system
// does one empty-query test per interval and nothing else changes. With one or more it counts our resort buildings (sign, lodge, station,
// depot, school, patrol) whose CurrentOverlayDistrict is a LeisureDistrict, writes one log line per change, and answers the ticket system:
// CitizenOnDistrictVisit (the guest is on the game's district visit, so the district's entry fee is already booked: DistrictCoverRule).
// The count feeds the hub note (CityStats.ParkDistrictBuildings). Read-only: it never writes a component. Never creates a district prefab
// (that would hand out paid content).
// Phase: GameSimulation, interval 256, not load-bearing. Logs: ARMED once per load, one first-scan line, one line per change (cap 8).
// Engine notes: EngineNotes/LeisureDistrictCheckSystem.md

using System;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class LeisureDistrictCheckSystem : GameSystemBase
    {
        // Cost: with a district, a Burst job reads the PrefabRef / CurrentOverlayDistrict columns of the city's
        // districted buildings on a worker against a small map of our prefabs; the scan reads the job of the previous scan (no wait), so the
        // counts lag one scan (256 frames). The first scan of a load completes at once (its line).
        private const int ChangeLinesMax = 8;
        private const int UpdateIntervalFrames = 256;

        private SkiPrefabCatalogSystem m_Catalog;
        private EntityQuery m_DistrictQuery;
        private EntityQuery m_InsideQuery;

        private bool m_Armed, m_FirstLogged;
        private ErrorLatch m_Error;
        private int m_Districts, m_Inside, m_Signs, m_Lodges, m_Others, m_Lines, m_Scans;
        private int m_LastDistricts, m_LastInside;
        private int m_CoveredGuests;
        // The count job: our prefabs -> kind (1 sign, 2 lodge, 3 other), counts [signs, lodges, others], the job in flight.
        private NativeParallelHashMap<Entity, byte> m_Kinds;
        private NativeArray<int> m_Counts;
        private JobHandle m_CountJob;
        private bool m_CountPending;

        /// <summary>At least one LeisureDistrict exists now (the last scan).</summary>
        internal bool DistrictInCity => m_Armed && m_Districts > 0;

        /// <summary>Our resort buildings inside a LeisureDistrict at the last scan (0 = none, or no district).</summary>
        internal int BuildingsInDistrict => m_Armed ? m_Inside : 0;

        internal void AddCovered(int people)
        {
            m_CoveredGuests += Math.Max(0, people);
        }

        /// <summary>The counted citizen is on the game's district visit: an enabled AreaVisitor (LeisureSystem.cs:1506-1523 sets it when the
        /// visit starts, the game's area visitor event system clears it at the end, :210-211). Main thread, one lookup per leisure arrival, only asked
        /// while a district exists.</summary>
        internal bool CitizenOnDistrictVisit(Entity citizen)
        {
            return citizen != Entity.Null && EntityManager.Exists(citizen) && EntityManager.HasComponent<Game.Citizens.AreaVisitor>(citizen) &&
                   EntityManager.IsComponentEnabled<Game.Citizens.AreaVisitor>(citizen) &&
                   EntityManager.GetComponentData<Game.Citizens.AreaVisitor>(citizen).m_VisitorEntity != Entity.Null;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_DistrictQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Areas.LeisureDistrict>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_InsideQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Areas.CurrentOverlayDistrict>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            Mod.Log.Info($"{nameof(LeisureDistrictCheckSystem)} created (a vanilla LeisureDistrict in the city, never DLC ownership)");
        }

        protected override void OnDestroy()
        {
            m_CountJob.Complete();
            if (m_Kinds.IsCreated)
                m_Kinds.Dispose();
            if (m_Counts.IsCreated)
                m_Counts.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_CountJob.Complete();
            m_CountPending = false;
            m_Armed = mode == GameMode.Game;
            m_FirstLogged = false;
            m_Districts = m_Inside = m_Signs = m_Lodges = m_Others = m_Lines = m_Scans = 0;
            m_LastDistricts = m_LastInside = 0;
            m_CoveredGuests = 0;
            if (m_Armed)
                SkiLog.Armed("LeisureDistrictCheck", "LeisureDistrictCheck: ARMED — keyed on a LeisureDistrict existing in the city, never on owning the DLC. With one, our ski " +
                             "buildings inside it are counted and a guest already on the district's visit (its entry fee booked by the game) skips the " +
                             "lift ticket: nobody pays twice. Our ski-day claims bypass the district and pay our ticket. With none, nothing changes");
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return UpdateIntervalFrames;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LeisureDistrictCheckSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed)
                return;
            try
            {
                Scan();
            }
            catch (Exception e)
            {
                m_Armed = false;
                m_Error.Fail(nameof(LeisureDistrictCheckSystem), " - the park district check stops until the next game load (tickets run " +
                                                                 "as before, no district cover). Please report this stack", e);
            }
        }

        private void Scan()
        {
            m_Scans++;
            m_LastDistricts = m_Districts;
            m_LastInside = m_Inside;
            m_Districts = m_DistrictQuery.CalculateEntityCount();
            if (m_Districts > 0)
                CountInside();   // sets m_Inside and the kinds from the job (one scan late after the first)
            else
            {
                m_CountJob.Complete();
                m_CountPending = false;
                m_Inside = m_Signs = m_Lodges = m_Others = 0;
            }
            if (!m_FirstLogged)
            {
                m_FirstLogged = true;
                Mod.Log.Info(m_Districts == 0
                    ? "LeisureDistrictCheck [first scan]: no park district in the city. Nothing to do"
                    : $"LeisureDistrictCheck [first scan]: {m_Districts} park district(s) in the city; {Describe()}");
                return;
            }
            if (DistrictCoverRule.LogsChange(m_LastDistricts, m_Districts, m_LastInside, m_Inside, m_Lines, ChangeLinesMax))
            {
                m_Lines++;
                Mod.Log.Info($"LeisureDistrictCheck [change]: {m_Districts} park district(s); {Describe()}" +
                             (m_Lines == ChangeLinesMax ? " (last change line this load)" : string.Empty));
            }
        }

        /// <summary>Our buildings inside a LeisureDistrict: the counts of the job scheduled last scan (finished long ago), then the next job.
        /// The first scan of a load waits for its own job.</summary>
        private void CountInside()
        {
            HarvestCount();
            if (!m_Kinds.IsCreated)
                m_Kinds = new NativeParallelHashMap<Entity, byte>(64, Allocator.Persistent);
            if (!m_Counts.IsCreated)
                m_Counts = new NativeArray<int>(3, Allocator.Persistent);
            m_Kinds.Clear();
            foreach (Entity p in m_Catalog.StationPrefabSet) m_Kinds.TryAdd(p, 3);
            foreach (Entity p in m_Catalog.DepotPrefabSet) m_Kinds.TryAdd(p, 3);
            foreach (Entity p in m_Catalog.SchoolPrefabSet) m_Kinds.TryAdd(p, 3);
            foreach (Entity p in m_Catalog.PatrolPrefabSet) m_Kinds.TryAdd(p, 3);
            foreach (Entity p in m_Catalog.LodgePrefabSet) { m_Kinds.Remove(p); m_Kinds.TryAdd(p, 2); }
            foreach (Entity p in m_Catalog.SignPrefabSet) { m_Kinds.Remove(p); m_Kinds.TryAdd(p, 1); }   // the old order: sign, lodge, other
            for (int i = 0; i < 3; i++)
                m_Counts[i] = 0;
            m_CountJob = new CountInsideJob
            {
                PrefabType = GetComponentTypeHandle<PrefabRef>(true),
                DistrictType = GetComponentTypeHandle<Game.Areas.CurrentOverlayDistrict>(true),
                LeisureDistricts = GetComponentLookup<Game.Areas.LeisureDistrict>(true),
                Kinds = m_Kinds,
                Counts = m_Counts,
            }.Schedule(m_InsideQuery, Dependency);
            Dependency = m_CountJob;
            m_CountPending = true;
            if (!m_FirstLogged)
                HarvestCount();   // the first scan's line counts this scan
        }

        private void HarvestCount()
        {
            if (!m_CountPending)
                return;
            m_CountJob.Complete();
            m_CountPending = false;
            m_Signs = m_Counts[0];
            m_Lodges = m_Counts[1];
            m_Others = m_Counts[2];
            m_Inside = m_Signs + m_Lodges + m_Others;
        }

        [BurstCompile]
        private struct CountInsideJob : IJobChunk
        {
            [ReadOnly] public ComponentTypeHandle<PrefabRef> PrefabType;
            [ReadOnly] public ComponentTypeHandle<Game.Areas.CurrentOverlayDistrict> DistrictType;
            [ReadOnly] public ComponentLookup<Game.Areas.LeisureDistrict> LeisureDistricts;
            [ReadOnly] public NativeParallelHashMap<Entity, byte> Kinds;
            public NativeArray<int> Counts;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<PrefabRef> prefabs = chunk.GetNativeArray(ref PrefabType);
                NativeArray<Game.Areas.CurrentOverlayDistrict> districts = chunk.GetNativeArray(ref DistrictType);
                for (int i = 0; i < prefabs.Length; i++)
                {
                    if (!Kinds.TryGetValue(prefabs[i].m_Prefab, out byte kind))
                        continue;
                    Entity district = districts[i].m_District;
                    if (district == Entity.Null || !LeisureDistricts.HasComponent(district))
                        continue;
                    Counts[kind - 1]++;
                }
            }
        }

        private string Describe()
        {
            return m_Inside == 0
                ? "none of our resort buildings stands inside one"
                : $"{m_Inside} of our resort buildings stand inside ({m_Signs} Welcome Sign(s), {m_Lodges} lodge(s), {m_Others} other); " +
                  "guests already on the district's visit skip the lift ticket";
        }

        /// <summary>DUMP: the last scan and the covered guests.</summary>
        internal void AppendDump(StringBuilder sb)
        {
            sb.Append("  park district check: armed ").Append(m_Armed).Append(", scans ").Append(m_Scans).Append(", districts ").Append(m_Districts)
              .Append(", our buildings inside ").Append(m_Inside).Append(" (signs ").Append(m_Signs).Append(", lodges ").Append(m_Lodges)
              .Append(", other ").Append(m_Others).Append("), guests covered by a paid entry ").Append(m_CoveredGuests).Append('\n');
        }
    }
}
