// Game 1.7.0f1 park rules on our resort buildings, put back to how 1.6.4 ran them. Our resort buildings (sign, lodges, bus depot, school,
// patrol HQ / huts: every SkiCatalog building row whose prefab has ParkData) are Park prefabs; 1.7.0 gave every Park rules 1.6.4 lacked:
//  P1 maintenance: the level falls to 0 off-road and drags the efficiency factor down; the pass puts the full pool back (no new data).
//  P2 visitor icons: VisitorNotifications is removed from our buildings (the game re-adds it at every load, so the pass repeats).
//  P3 capacity: the VisitLocationData of our prefab entities is removed (lodges get their lunch seats as capacity instead).
//  P4 bus depot leisure: the depot's LeisureProvider data and instance tag are removed, so leisure seekers skip it.
//  P5 running costs: the lodge prefabs' upkeep and workplaces, the school's workplaces and the bus depot's upkeep = SkiCatalog, at every
//     Game load and once more at the first pass (KeepCatalogValues), with P3's seats: a mod that loads after ours can write them last.
// LeisureProvider, LocationVisitor and the vanilla Park component stay on the other buildings: the ski day (SkiDaySystem) and vanilla
// leisure use them.
// Anchor (Mod.cs): AFTER ParkAISystem with its interval (1024 frames), so this inherits its offset and runs in its frame.
// Logs: "created", ARMED once per load with the prefab line, one "ParkRules [fix]" line per load with the first-pass counts, "!!!" once.
// Engine notes: EngineNotes/ResortParkRulesSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Notifications;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace SkiResortMod.Systems
{
    public sealed partial class ResortParkRulesSystem : GameSystemBase
    {
        // Cost: the pass reads only the PrefabRef column of the city's Park buildings (no job wait), keeps ours, and
        // fixes P1 in a job scheduled after ParkAISystem's (no main-thread wait on the Park / Efficiency writers: the old main-thread reads
        // cost 4.6 ms per pass on a 458k-household city). P2 / P4 ride in the same job: the icons off through the IconCommandBuffer, the
        // components off through an EndFrameBarrier buffer. A main-thread RemoveComponent is a structural change: it completed every job
        // of the city (EntityDataAccess.BeforeStructuralChange), 32 ms in the first pass after a load on a 1M-population city.
        // No pass completes its own job: the next pass harvests the counts (1024 frames later), so the [fix] line comes at the second pass.
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private IconCommandSystem m_IconCommands;
        private EndFrameBarrier m_EndFrameBarrier;   // P2 / P4 removals (open in GameSimulation: BARRIERPHASE)
        private EntityQuery m_ParkQuery;
        private EntityQuery m_ParkNotificationParamQuery;
        private EntityQuery m_VisitorNotificationParamQuery;

        private readonly HashSet<Entity> m_OurPrefabs = new HashSet<Entity>();
        private readonly HashSet<Entity> m_DepotPrefabs = new HashSet<Entity>();
        private bool m_Armed, m_Disabled, m_FirstPassDone, m_FirstPassLinePending;
        private readonly Dictionary<Entity, int> m_SeatsByPrefab = new Dictionary<Entity, int>();   // lodge prefab -> its catalog seats
        private ErrorLatch m_Error;

        // Counts for the DUMP / the first-pass line (this load).
        private int m_Passes, m_Buildings, m_Refilled, m_FactorsReset, m_LowMaintCleared, m_VisitorRemoved, m_CapacityRemoved, m_SeatsSet,
            m_DepotLeisureDataRemoved, m_DepotLeisureTagRemoved, m_CostsSet;

        // The P1 job of the last pass and its counts (0 refilled, 1 factor reset, 2 Low maintenance cleared), added up at the next pass.
        private JobHandle m_FixJob;
        private bool m_FixPending;
        private NativeArray<int> m_FixCounts;
        private readonly List<Entity> m_Ours = new List<Entity>(16);
        private readonly List<Entity> m_DropVisitor = new List<Entity>(8);
        private readonly List<Entity> m_DropLeisure = new List<Entity>(2);
        // The buildings whose VisitorNotifications the last pass queued for removal. The component stays until the buffer plays back
        // (the next frame), so VisitLocationNotificationSystem (interval 64) may still set a visitor icon on them in that frame. This
        // pass takes both visitor icons off them once more (a Remove of an absent icon does nothing, IconCommandSystem.ProcessCommands).
        private readonly List<Entity> m_DroppedLastPass = new List<Entity>(8);

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 262144 / Game.Simulation.ParkAISystem.kUpdatesPerDay;

        /// <summary>P1 on our resort buildings: the full maintenance pool, the ParkMaintenance factor 1, the Low maintenance icon off.
        /// P2: the visitor icons off and VisitorNotifications removed (DropVisitor). P4: the depot's LeisureProvider tag removed (DropLeisure).
        /// The removals go into an EndFrameBarrier buffer: no structural change on the main thread.</summary>
        [BurstCompile]
        private struct MaintenanceFixJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Buildings;
            [ReadOnly] public NativeArray<Entity> DropVisitor;
            [ReadOnly] public NativeArray<Entity> DropLeisure;
            [ReadOnly] public NativeArray<Entity> RecheckIcons;
            [ReadOnly] public ComponentLookup<VisitorNotifications> VisitorNotes;
            public bool HasVisitorParams;
            public Entity NoVisitorsIcon, CrowdedIcon;
            public EntityCommandBuffer Commands;
            [ReadOnly] public ComponentLookup<PrefabRef> PrefabRefs;
            [ReadOnly] public ComponentLookup<ParkData> ParkDatas;
            public ComponentLookup<Game.Buildings.Park> Parks;
            public BufferLookup<Efficiency> Efficiencies;
            public ComponentLookup<ParkNotifications> Notifications;
            public IconCommandBuffer Icons;
            public bool HasParkParams;
            public Entity LowMaintenanceIcon;
            public NativeArray<int> Counts;

            public void Execute()
            {
                for (int i = 0; i < Buildings.Length; i++)
                {
                    Entity b = Buildings[i];
                    if (!PrefabRefs.TryGetComponent(b, out PrefabRef prefabRef) || !ParkDatas.TryGetComponent(prefabRef.m_Prefab, out ParkData parkData) ||
                        !Parks.TryGetComponent(b, out Game.Buildings.Park park))
                        continue;
                    if (park.m_Maintenance < parkData.m_MaintenancePool)
                    {
                        park.m_Maintenance = parkData.m_MaintenancePool;
                        Parks[b] = park;
                        Counts[0]++;
                    }
                    if (Efficiencies.TryGetBuffer(b, out DynamicBuffer<Efficiency> factors) &&
                        ParkRules.HasFactorBelowOne(factors, EfficiencyFactor.ParkMaintenance))
                    {
                        BuildingUtils.SetEfficiencyFactor(factors, EfficiencyFactor.ParkMaintenance, 1f);
                        Counts[1]++;
                    }
                    if (Notifications.TryGetComponent(b, out ParkNotifications pn) && (pn.m_Flags & ParkNotificationFlags.LowMaintenance) != 0)
                    {
                        if (HasParkParams)
                            Icons.Remove(b, LowMaintenanceIcon);
                        pn.m_Flags &= ~ParkNotificationFlags.LowMaintenance;
                        Notifications[b] = pn;
                        Counts[2]++;
                    }
                }
                for (int i = 0; i < DropVisitor.Length; i++)
                {
                    Entity b = DropVisitor[i];
                    if (HasVisitorParams && VisitorNotes.TryGetComponent(b, out VisitorNotifications vn))
                    {
                        if ((vn.m_Flags & VisitorNotificationFlags.NoVisitors) != 0)
                            Icons.Remove(b, NoVisitorsIcon);
                        if ((vn.m_Flags & VisitorNotificationFlags.Crowded) != 0)
                            Icons.Remove(b, CrowdedIcon);
                    }
                    Commands.RemoveComponent<VisitorNotifications>(b);
                }
                for (int i = 0; i < DropLeisure.Length; i++)
                    Commands.RemoveComponent<Game.Buildings.LeisureProvider>(DropLeisure[i]);
                for (int i = 0; i < RecheckIcons.Length && HasVisitorParams; i++)
                {
                    Entity b = RecheckIcons[i];
                    if (!PrefabRefs.HasComponent(b) || VisitorNotes.HasComponent(b))
                        continue;   // gone, or the game added the component back (this pass's drop list has it then)
                    Icons.Remove(b, NoVisitorsIcon);
                    Icons.Remove(b, CrowdedIcon);
                }
            }
        }

        protected override void OnDestroy()
        {
            m_FixJob.Complete();
            if (m_FixCounts.IsCreated)
                m_FixCounts.Dispose();
            base.OnDestroy();
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<ParkData>(isReadOnly: true);
            GetComponentLookup<Game.Buildings.Park>(isReadOnly: false);
            GetBufferLookup<Efficiency>(isReadOnly: false);
            GetComponentLookup<ParkNotifications>(isReadOnly: false);
            GetComponentLookup<VisitorNotifications>(isReadOnly: true);
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_IconCommands = World.GetOrCreateSystemManaged<IconCommandSystem>();
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_ParkQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<Game.Buildings.Park>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
            });
            m_ParkNotificationParamQuery = GetEntityQuery(ComponentType.ReadOnly<ParkNotificationParameterData>());
            m_VisitorNotificationParamQuery = GetEntityQuery(ComponentType.ReadOnly<VisitorNotificationParameterData>());
            Mod.Log.Info($"{nameof(ResortParkRulesSystem)} created (game 1.7 park maintenance, visitor icons and capacity off on resort buildings)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_FirstPassDone = m_FirstPassLinePending = false;
            m_Passes = m_Buildings = m_Refilled = m_FactorsReset = m_LowMaintCleared = m_VisitorRemoved = m_CapacityRemoved = m_SeatsSet = 0;
            m_DepotLeisureDataRemoved = m_DepotLeisureTagRemoved = m_CostsSet = 0;
            m_SeatsByPrefab.Clear();
            m_OurPrefabs.Clear();
            m_DepotPrefabs.Clear();
            m_DroppedLastPass.Clear();
            m_FixJob.Complete();
            m_FixPending = false;
            if (!m_Armed)
                return;
            try
            {
                ResolvePrefabs();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(ResortParkRulesSystem), " at load - resort buildings keep the game's park rules this load (maintenance, " +
                                                             "visitor icons). Please report this stack", e);
            }
        }

        /// <summary>Every SkiCatalog building row with ParkData: lodges get VisitLocationData = their seats, the others lose it (P3).</summary>
        private void ResolvePrefabs()
        {
            var names = new List<string>(16);
            for (int i = 0; i < SkiCatalog.Signs.Count; i++) names.Add(SkiCatalog.Signs[i].Prefab);
            for (int i = 0; i < SkiCatalog.Lodges.Count; i++) names.Add(SkiCatalog.Lodges[i].Prefab);
            for (int i = 0; i < SkiCatalog.Depots.Count; i++) names.Add(SkiCatalog.Depots[i].Prefab);
            for (int i = 0; i < SkiCatalog.Schools.Count; i++) names.Add(SkiCatalog.Schools[i].Prefab);
            for (int i = 0; i < SkiCatalog.Patrols.Count; i++) names.Add(SkiCatalog.Patrols[i].Prefab);
            var seatsByName = new Dictionary<string, int>(SkiCatalog.Lodges.Count);
            for (int i = 0; i < SkiCatalog.Lodges.Count; i++) seatsByName[SkiCatalog.Lodges[i].Prefab] = SkiCatalog.Lodges[i].Seats;
            var found = new List<string>(names.Count);
            var seatsLine = new System.Text.StringBuilder();
            var changes = new System.Text.StringBuilder();   // the live before -> after values, on their own line
            for (int i = 0; i < names.Count; i++)
            {
                Entity prefab = m_PrefabCatalog.EntityOf(names[i]);
                if (prefab == Entity.Null || !EntityManager.HasComponent<ParkData>(prefab) || !m_OurPrefabs.Add(prefab))
                    continue;
                if (seatsByName.TryGetValue(names[i], out int seats) && seats > 0)
                {
                    int before = EntityManager.TryGetComponent(prefab, out VisitLocationData had) ? had.m_Capacity : -1;
                    if (before >= 0)
                        EntityManager.SetComponentData(prefab, new VisitLocationData { m_Capacity = seats });
                    else
                        EntityManager.AddComponentData(prefab, new VisitLocationData { m_Capacity = seats });
                    m_SeatsByPrefab[prefab] = seats;
                    m_SeatsSet++;
                    seatsLine.Append(' ').Append(names[i]).Append(' ').Append(seats).Append(';');
                    if (before != seats)
                        changes.Append(' ').Append(names[i]).Append(" seats ").Append(before < 0 ? "none" : before.ToString()).Append(" -> ").Append(seats).Append(';');
                }
                else if (EntityManager.HasComponent<VisitLocationData>(prefab))
                {
                    EntityManager.RemoveComponent<VisitLocationData>(prefab);
                    m_CapacityRemoved++;
                }
                found.Add(names[i]);
            }
            // P4: the depot is no leisure venue.
            for (int i = 0; i < SkiCatalog.Depots.Count; i++)
            {
                Entity prefab = m_PrefabCatalog.EntityOf(SkiCatalog.Depots[i].Prefab);
                if (prefab == Entity.Null || !m_DepotPrefabs.Add(prefab))
                    continue;
                if (EntityManager.HasComponent<LeisureProviderData>(prefab))
                {
                    EntityManager.RemoveComponent<LeisureProviderData>(prefab);
                    m_DepotLeisureDataRemoved++;
                }
            }
            string costs = WriteRunningCosts(changes) + WriteSchoolJobs(changes) + WriteDepotCosts(changes);
            SkiLog.Armed("ParkRules", $"ParkRules: ARMED - {m_OurPrefabs.Count} resort Park prefabs ({string.Join(", ", found)}): park maintenance kept " +
                         $"full (factor 1, no Low maintenance icon, no van), no visitor icons, lodge capacity = lunch seats ({m_SeatsSet} set:{seatsLine}), " +
                         "no visitor capacity on the others; bus depot no leisure venue; " +
                         $"running costs ({m_CostsSet} set:{costs})");
            Mod.Log.Info(changes.Length == 0 && m_CapacityRemoved == 0 && m_DepotLeisureDataRemoved == 0
                ? "ParkRules [prefabs]: no change needed (the prefabs hold the catalog's values)"
                : $"ParkRules [prefabs]: changed{changes}; {m_CapacityRemoved} visitor capacities removed, {m_DepotLeisureDataRemoved} depot leisure data removed");
        }

        /// <summary>P5 for the ski school: its prefab's workplaces become its catalog row (SchoolDef.Jobs). Its upkeep is the file's.</summary>
        private string WriteSchoolJobs(System.Text.StringBuilder changes)
        {
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < SkiCatalog.Schools.Count; i++)
            {
                SchoolDef d = SkiCatalog.Schools[i];
                Entity prefab = m_PrefabCatalog.EntityOf(d.Prefab);
                if (prefab == Entity.Null || !EntityManager.TryGetComponent(prefab, out WorkplaceData workplace))
                    continue;
                int was = workplace.m_MaxWorkers;
                if (was != d.Jobs)
                {
                    workplace.m_MaxWorkers = d.Jobs;
                    EntityManager.SetComponentData(prefab, workplace);   // perf-sync-ok: at the load and its first pass, only a changed value
                }
                m_CostsSet++;
                line.Append(' ').Append(d.Prefab).Append(" jobs ").Append(d.Jobs).Append(';');
                if (was != d.Jobs)
                    changes.Append(' ').Append(d.Prefab).Append(" jobs ").Append(was).Append(" -> ").Append(d.Jobs).Append(';');
            }
            return line.ToString();
        }

        /// <summary>P5: each lodge prefab's money upkeep and workplaces become its catalog row (LodgeDef.Upkeep / Jobs). A prefab without
        /// a Workplace stays without one: its jobs ride on the sign (SignJobs). Returns the values set; the changed ones go to
        /// <paramref name="changes"/> as "before -> after".</summary>
        private string WriteRunningCosts(System.Text.StringBuilder changes)
        {
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < SkiCatalog.Lodges.Count; i++)
            {
                LodgeDef d = SkiCatalog.Lodges[i];
                Entity prefab = m_PrefabCatalog.EntityOf(d.Prefab);
                if (prefab == Entity.Null)
                    continue;
                int upkeepWas = WriteUpkeep(prefab, d.Upkeep), jobsWas = -1;
                if (d.Jobs > 0 && EntityManager.TryGetComponent(prefab, out WorkplaceData workplace))
                {
                    jobsWas = workplace.m_MaxWorkers;
                    if (jobsWas != d.Jobs)
                    {
                        workplace.m_MaxWorkers = d.Jobs;
                        EntityManager.SetComponentData(prefab, workplace);
                    }
                }
                if (upkeepWas < 0 && jobsWas < 0)
                    continue;
                m_CostsSet++;
                line.Append(' ').Append(d.Prefab).Append(" upkeep ").Append(upkeepWas < 0 ? "none" : d.Upkeep.ToString())
                    .Append(", jobs ").Append(jobsWas < 0 ? "on the sign" : d.Jobs.ToString()).Append(';');
                if (upkeepWas >= 0 && upkeepWas != d.Upkeep)
                    changes.Append(' ').Append(d.Prefab).Append(" upkeep ").Append(upkeepWas).Append(" -> ").Append(d.Upkeep).Append(';');
                if (jobsWas >= 0 && jobsWas != d.Jobs)
                    changes.Append(' ').Append(d.Prefab).Append(" jobs ").Append(jobsWas).Append(" -> ").Append(d.Jobs).Append(';');
            }
            return line.ToString();
        }

        /// <summary>P5 for the bus depot: its money upkeep becomes its catalog row (DepotDef.Upkeep). Its build price is the file's.</summary>
        private string WriteDepotCosts(System.Text.StringBuilder changes)
        {
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < SkiCatalog.Depots.Count; i++)
            {
                DepotDef d = SkiCatalog.Depots[i];
                Entity prefab = m_PrefabCatalog.EntityOf(d.Prefab);
                if (prefab == Entity.Null)
                    continue;
                int upkeepWas = WriteUpkeep(prefab, d.Upkeep);
                if (upkeepWas < 0)
                    continue;
                m_CostsSet++;
                line.Append(' ').Append(d.Prefab).Append(" upkeep ").Append(d.Upkeep).Append(';');
                if (upkeepWas != d.Upkeep)
                    changes.Append(' ').Append(d.Prefab).Append(" upkeep ").Append(upkeepWas).Append(" -> ").Append(d.Upkeep).Append(';');
            }
            return line.ToString();
        }

        /// <summary>The money upkeep of a building prefab: the row the city budget bills and the number other readers show.</summary>
        /// <returns>The amount before, -1 when the prefab has no money upkeep (nothing is written then).</returns>
        private int WriteUpkeep(Entity prefab, int upkeep)
        {
            int was = -1;
            if (EntityManager.TryGetBuffer(prefab, isReadOnly: true, out DynamicBuffer<ServiceUpkeepData> upkeeps))
            {
                for (int k = 0; k < upkeeps.Length; k++)
                {
                    ServiceUpkeepData u = upkeeps[k];
                    if (u.m_Upkeep.m_Resource != Game.Economy.Resource.Money)
                        continue;
                    was = u.m_Upkeep.m_Amount;
                    if (was != upkeep)
                    {
                        u.m_Upkeep.m_Amount = upkeep;
                        DynamicBuffer<ServiceUpkeepData> writable = EntityManager.GetBuffer<ServiceUpkeepData>(prefab);
                        writable[k] = u;
                    }
                    break;
                }
            }
            if (was >= 0 && EntityManager.TryGetComponent(prefab, out ConsumptionData consumption) && consumption.m_Upkeep != upkeep)
            {
                consumption.m_Upkeep = upkeep;   // the editor's and the dev panel's readers
                EntityManager.SetComponentData(prefab, consumption);   // perf-sync-ok: at the load and its first pass, only a changed value
            }
            return was;
        }

        /// <summary>P3 and P5 again at the first pass: another mod can write the jobs, the upkeep or the seats of our prefabs in its own load step,
        /// after ours (the order is the mods' load order). Only a value that changed is written, one line per load when there was one.</summary>
        private void KeepCatalogValues()
        {
            var changes = new System.Text.StringBuilder();
            int costs = m_CostsSet;
            foreach (KeyValuePair<Entity, int> s in m_SeatsByPrefab)
            {
                if (!EntityManager.TryGetComponent(s.Key, out VisitLocationData v) || v.m_Capacity == s.Value)
                    continue;
                EntityManager.SetComponentData(s.Key, new VisitLocationData { m_Capacity = s.Value });   // perf-sync-ok: the load's first pass, only a changed value
                changes.Append(" seats ").Append(v.m_Capacity).Append(" -> ").Append(s.Value).Append(';');
            }
            WriteRunningCosts(changes);
            WriteSchoolJobs(changes);
            WriteDepotCosts(changes);
            m_CostsSet = costs;
            if (changes.Length > 0)
                Mod.Log.Info($"ParkRules [prefabs]: another mod changed our buildings during the load, the catalog's values are back:{changes}");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(ResortParkRulesSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled || m_OurPrefabs.Count == 0)
                return;
            try
            {
                Pass();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(ResortParkRulesSystem), " - resort buildings fall back to the game's park rules until the next load. " +
                                                            "Please report this stack", e);
            }
        }

        private void Pass()
        {
            m_Passes++;
            HarvestFix();
            if (!m_FirstPassDone)
                KeepCatalogValues();
            if (m_FirstPassLinePending)
            {
                // The first pass's counts: its job and its buffer finished long ago (one pass is 1024 frames), so this waits for nothing.
                m_FirstPassLinePending = false;
                Mod.Log.Info($"ParkRules [fix] first pass: {m_Buildings} resort buildings; maintenance refilled {m_Refilled}, factor reset " +
                             $"{m_FactorsReset}, Low maintenance cleared {m_LowMaintCleared}, visitor icons component removed {m_VisitorRemoved}, depot leisure tag removed {m_DepotLeisureTagRemoved}" +
                             " [cost] P1 / P2 / P4 in a job, no main-thread wait; the counts at the second pass");
            }
            bool hasParkParams = !m_ParkNotificationParamQuery.IsEmptyIgnoreFilter;
            bool hasVisitorParams = !m_VisitorNotificationParamQuery.IsEmptyIgnoreFilter;
            ParkNotificationParameterData parkParams = hasParkParams ? m_ParkNotificationParamQuery.GetSingleton<ParkNotificationParameterData>() : default;
            VisitorNotificationParameterData visitorParams =
                hasVisitorParams ? m_VisitorNotificationParamQuery.GetSingleton<VisitorNotificationParameterData>() : default;

            // Ours among the city's parks: one copy of the entity and PrefabRef columns (ToComponentDataArray waits on PrefabRef writers
            // only). Destroyed, VisitorNotifications and LeisureProvider are archetype checks (no wait). A building queued for a removal
            // still has the component until the buffer plays back (the next frame); the next pass is 1024 frames later.
            EntityManager em = EntityManager;
            m_Ours.Clear();
            m_DropVisitor.Clear();
            m_DropLeisure.Clear();
            using (NativeArray<Entity> parks = m_ParkQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> prefabs = m_ParkQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < parks.Length; i++)
                {
                    Entity b = parks[i], prefab = prefabs[i].m_Prefab;
                    if (!m_OurPrefabs.Contains(prefab) || em.HasComponent<Destroyed>(b))
                        continue;
                    m_Ours.Add(b);
                    if (m_DepotPrefabs.Contains(prefab) && em.HasComponent<Game.Buildings.LeisureProvider>(b))
                        m_DropLeisure.Add(b);   // P4: the depot's leisure tag off
                    if (em.HasComponent<VisitorNotifications>(b))
                        m_DropVisitor.Add(b);   // P2: the game re-adds it at every load
                }
            }
            int buildings = m_Ours.Count;
            m_Buildings = buildings;

            // P1, P2 and P4 in a job after ParkAISystem's (Dependency): no main-thread wait on the Park / Efficiency / VisitorNotifications
            // writers, and the removals go through the EndFrameBarrier buffer (no structural change here). The drops are subsets of ours.
            if (buildings > 0)
            {
                if (!m_FixCounts.IsCreated)
                    m_FixCounts = new NativeArray<int>(3, Allocator.Persistent);
                for (int i = 0; i < 3; i++)
                    m_FixCounts[i] = 0;
                var list = new NativeArray<Entity>(buildings, Allocator.TempJob);
                for (int i = 0; i < buildings; i++)
                    list[i] = m_Ours[i];
                var dropVisitor = new NativeArray<Entity>(m_DropVisitor.Count, Allocator.TempJob);
                for (int i = 0; i < m_DropVisitor.Count; i++)
                    dropVisitor[i] = m_DropVisitor[i];
                var dropLeisure = new NativeArray<Entity>(m_DropLeisure.Count, Allocator.TempJob);
                for (int i = 0; i < m_DropLeisure.Count; i++)
                    dropLeisure[i] = m_DropLeisure[i];
                var recheck = new NativeArray<Entity>(m_DroppedLastPass.Count, Allocator.TempJob);
                for (int i = 0; i < m_DroppedLastPass.Count; i++)
                    recheck[i] = m_DroppedLastPass[i];
                JobHandle h;
                try
                {
                    h = new MaintenanceFixJob
                    {
                        Buildings = list,
                        DropVisitor = dropVisitor,
                        DropLeisure = dropLeisure,
                        RecheckIcons = recheck,
                        VisitorNotes = GetComponentLookup<VisitorNotifications>(true),
                        HasVisitorParams = hasVisitorParams,
                        NoVisitorsIcon = visitorParams.m_NoVisitorsNotificationPrefab,
                        CrowdedIcon = visitorParams.m_CrowdedNotificationPrefab,
                        Commands = m_EndFrameBarrier.CreateCommandBuffer(),
                        PrefabRefs = GetComponentLookup<PrefabRef>(true),
                        ParkDatas = GetComponentLookup<ParkData>(true),
                        Parks = GetComponentLookup<Game.Buildings.Park>(false),
                        Efficiencies = GetBufferLookup<Efficiency>(false),
                        Notifications = GetComponentLookup<ParkNotifications>(false),
                        Icons = m_IconCommands.CreateCommandBuffer(),
                        HasParkParams = hasParkParams,
                        LowMaintenanceIcon = parkParams.m_LowMaintenanceNotificationPrefab,
                        Counts = m_FixCounts,
                    }.Schedule(Dependency);
                }
                catch
                {
                    list.Dispose();
                    dropVisitor.Dispose();
                    dropLeisure.Dispose();
                    recheck.Dispose();
                    throw;
                }
                list.Dispose(h);
                dropVisitor.Dispose(h);
                dropLeisure.Dispose(h);
                recheck.Dispose(h);
                m_IconCommands.AddCommandBufferWriter(h);
                m_EndFrameBarrier.AddJobHandleForProducer(h);
                m_VisitorRemoved += m_DropVisitor.Count;
                m_DepotLeisureTagRemoved += m_DropLeisure.Count;
                m_DroppedLastPass.Clear();
                m_DroppedLastPass.AddRange(m_DropVisitor);
                Dependency = h;
                m_FixJob = h;
                m_FixPending = true;
            }

            if (!m_FirstPassDone)
            {
                m_FirstPassDone = true;
                m_FirstPassLinePending = true;   // the [fix] line at the next pass, with this pass's job counts
            }
        }

        /// <summary>Adds the last P1 job's counts (it finished long ago: one pass is 1024 frames; SystemBase completed it with the last
        /// Dependency before this update).</summary>
        private void HarvestFix()
        {
            if (!m_FixPending)
                return;
            m_FixJob.Complete();
            m_FixPending = false;
            m_Refilled += m_FixCounts[0];
            m_FactorsReset += m_FixCounts[1];
            m_LowMaintCleared += m_FixCounts[2];
        }

        /// <summary>DUMP line (Ctrl+Alt+G and the bridge).</summary>
        internal void AppendDump(System.Text.StringBuilder sb) => sb.Append("  ").Append(
            $"ParkRules: armed {m_Armed}, disabled {m_Disabled}, prefabs {m_OurPrefabs.Count} (seats set {m_SeatsSet}, capacity removed {m_CapacityRemoved}, lodge costs set {m_CostsSet}), passes " +
            $"{m_Passes}, buildings {m_Buildings}; refilled {m_Refilled}, factor reset {m_FactorsReset}, Low maintenance cleared " +
            $"{m_LowMaintCleared}, visitor component removed {m_VisitorRemoved}, depot leisure data/tag removed {m_DepotLeisureDataRemoved}/" +
            $"{m_DepotLeisureTagRemoved}").Append('\n');
    }

    /// <summary>The pure part (test host).</summary>
    public static class ParkRules
    {
        public static bool HasFactorBelowOne(DynamicBuffer<Efficiency> factors, EfficiencyFactor which)
        {
            for (int i = 0; i < factors.Length; i++)
            {
                if (factors[i].m_Factor == which)
                    return factors[i].m_Efficiency < 1f;
            }
            return false;
        }

        /// <summary>The score paths read ParkMaintenance as 1 (game 1.7 factor, never part of the resort score; merged vanilla parks too).</summary>
        public static bool IgnoredInScore(EfficiencyFactor factor) => factor == EfficiencyFactor.ParkMaintenance;
    }
}
