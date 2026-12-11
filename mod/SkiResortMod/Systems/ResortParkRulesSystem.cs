// Game 1.7.0f1 park rules on our resort buildings, put back to how 1.0.4 ran on 1.6.4 (hotfix 1.0.5, DECISIONS 701, AUDIT rows 8 and 9).
// Decompile 1.7.0f1. Our resort buildings (sign, lodges, bus depot, school, patrol HQ / huts: every SkiCatalog building row whose prefab
// has ParkData) are Park prefabs. 1.7.0 gave every Park three new rules that 1.6.4 did not have:
//  P1 maintenance: ParkAISystem.cs:139-151 writes EfficiencyFactor.ParkMaintenance from the maintenance level and raises the
//     LowMaintenance icon (:152-159, :190-209). Our off-road buildings get no park maintenance service, so the level falls to 0 and the
//     factor to its floor (field 2026-12-02: patrol, huts, lodges at 5 %). Fix: right after ParkAISystem, the level goes back to the full
//     pool (Park.m_Maintenance, an existing saved field: no new data), the factor to 1 and a LowMaintenance flag + icon is cleared. A full
//     pool also means no maintenance request (GetMaintenancePriority :393-396 is <= 0), so no van drives to an off-road building.
//  P2 visitor icons: Park.cs GetArchetypeComponents adds VisitorNotifications; VisitLocationNotificationSystem raises "No visitors"
//     (empty for 0.25 day) and "Too crowded" on it. Fix: the component is removed from our buildings (its icons first), so that system's
//     query (VisitorNotifications + LocationVisitor) skips them. RequiredComponentSystem.cs:2073 adds it back at every load and a new
//     building gets it from its archetype: the pass removes it again.
//  P3 capacity: Park.LateInitialize gives every Park prefab a VisitLocationData (default capacity 15, LeisureConfigPrefab.cs:36). It
//     drives the "Too crowded" occupancy, the leisure pathfind capacity penalty and the 2x hard cap (CitizenPathfindSetup.cs:408-419),
//     the stay's occupancy value (LeisureSystem.cs:756) and the city leisure capacity stats. 1.6.4 had no capacity. Fix: removed from our
//     prefab entities at every Game load; with none, LeisureUtils.TryGetProviderCapacity is false: occupancy reads 0 / "none" (-1), the
//     1.6.4 shape. Prefab entities are not saved.
//     1.0.5 capacity round (DECISIONS 704, CAPACITY-1.0.5.md section 10.1): LODGES now get a real capacity = their lunch seats
//     (LodgeDef.Seats = SkiCatalog.LunchSeatRatio x skiers a day: 100 / 55 / 200 / 135 / 300), set on the prefab entity at every Game load
//     (Add or Set; LateInitialize runs once per prefab entity creation, Game.Prefabs init pass :163-190 in 1.7.0f1, so nothing overwrites it).
//     SkiDaySystem keeps only the lunch share of our claimed skiers in a lodge's LocationVisitor buffer, so occupancy = (town visitors +
//     lunch skiers) / seats. Sign, depot, school and patrol keep the removal (no capacity).
//  P4 bus depot leisure: SkiBusDepot carries a vanilla LeisureProvider (efficiency 10, CityIndoors; a clone leftover, never meant as a
//     venue), so town leisure seekers could pick it. Fix: LeisureProviderData removed from the depot prefab entities at every Game load
//     (CitizenPathfindSetup.cs:305 rejects a target without it: NotLeisureProvider; LeisureSystem, AttractionSystem and LeisureUtils read
//     it with HasComponent / TryGetComponent), and the instance tag Game.Buildings.LeisureProvider (Prefabs/LeisureProvider.cs
//     GetArchetypeComponents, saved as IEmptySerializable) removed from placed depots by the pass, so the leisure target query, city
//     leisure statistics and leisure district updates skip them. Nothing re-adds the tag at load (RequiredComponentSystem's re-add query
//     m_LeisureQuery needs CompanyData). LocationVisitor stays (Park adds it too; vanilla empties it as visitors leave).
//  P5 lodge running costs: each lodge prefab entity's money upkeep and workplaces are set to its SkiCatalog row (LodgeDef.Upkeep / Jobs)
//     at every Game load, so a released save keeps its buildings and bills the catalog. Decompile 1.6.0f1 for P5: the budget and the upkeep payment read the
//     prefab's ServiceUpkeepData buffer on every update (CityServiceBudgetSystem.cs:392-397, CityServiceUpkeepSystem.cs:140 and :268),
//     which BuildingInitializeSystem.cs:1166-1192 filled from ServiceConsumption.m_Upkeep; the building panel and the build tooltip read
//     the same buffer. OffSeasonStaffSystem takes a lodge's full staff from WorkplaceData.m_MaxWorkers on every poll and MountainJobs
//     reads it for an off-road lodge, so placed lodges follow and the game's tick lays the surplus off. A new lodge starts at the row
//     (CityServiceWorkplaceInitializeSystem.cs:98-102). The shipped prefab files keep their numbers (LodgeDef.PrefabUpkeep / PrefabJobs).
// LeisureProvider, LocationVisitor and the vanilla Park component stay on the other buildings: the ski day (SkiDaySystem) and vanilla
// leisure use them.
// Anchor (Mod.cs): AFTER ParkAISystem with its interval (1024 frames), so this inherits its offset and runs in its frame.
// Logs: "created", ARMED once per load with the prefab line, one "ParkRules [fix]" line per load with the first-pass counts, "!!!" once.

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
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class ResortParkRulesSystem : GameSystemBase
    {
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private IconCommandSystem m_IconCommands;
        private EntityQuery m_ParkQuery;
        private EntityQuery m_ParkNotificationParamQuery;
        private EntityQuery m_VisitorNotificationParamQuery;

        private readonly HashSet<Entity> m_OurPrefabs = new HashSet<Entity>();
        private readonly HashSet<Entity> m_DepotPrefabs = new HashSet<Entity>();
        private bool m_Armed, m_Disabled, m_ErrorLogged, m_FirstPassLogged;

        // Counts for the DUMP / the first-pass line (this load).
        private int m_Passes, m_Buildings, m_Refilled, m_FactorsReset, m_LowMaintCleared, m_VisitorRemoved, m_CapacityRemoved, m_SeatsSet,
            m_DepotLeisureDataRemoved, m_DepotLeisureTagRemoved, m_CostsSet;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 262144 / Game.Simulation.ParkAISystem.kUpdatesPerDay;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_IconCommands = World.GetOrCreateSystemManaged<IconCommandSystem>();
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
            m_Disabled = m_ErrorLogged = m_FirstPassLogged = false;
            m_Passes = m_Buildings = m_Refilled = m_FactorsReset = m_LowMaintCleared = m_VisitorRemoved = m_CapacityRemoved = m_SeatsSet = 0;
            m_DepotLeisureDataRemoved = m_DepotLeisureTagRemoved = m_CostsSet = 0;
            m_OurPrefabs.Clear();
            m_DepotPrefabs.Clear();
            if (!m_Armed)
                return;
            try
            {
                ResolvePrefabs();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_ErrorLogged = true;
                Mod.Log.Error($"!!! {nameof(ResortParkRulesSystem)} EXCEPTION at load - resort buildings keep the game's park rules this load " +
                              $"(maintenance, visitor icons). Please report this stack:\n{e}");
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
            var changes = new System.Text.StringBuilder();   // r101: the live before -> after values, on their own line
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
            string costs = WriteRunningCosts(changes);
            SkiLog.Armed("ParkRules", $"ParkRules: ARMED - {m_OurPrefabs.Count} resort Park prefabs ({string.Join(", ", found)}): park maintenance kept " +
                         $"full (factor 1, no Low maintenance icon, no van), no visitor icons, lodge capacity = lunch seats ({m_SeatsSet} set:{seatsLine}), " +
                         "no visitor capacity on the others; bus depot no leisure venue; " +
                         $"lodge running costs ({m_CostsSet} set:{costs})");
            Mod.Log.Info(changes.Length == 0 && m_CapacityRemoved == 0 && m_DepotLeisureDataRemoved == 0
                ? "ParkRules [prefabs]: no change needed (the prefabs hold the catalog's values)"
                : $"ParkRules [prefabs]: changed{changes}; {m_CapacityRemoved} visitor capacities removed, {m_DepotLeisureDataRemoved} depot leisure data removed");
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
                int upkeepWas = -1, jobsWas = -1;
                if (EntityManager.TryGetBuffer(prefab, isReadOnly: false, out DynamicBuffer<ServiceUpkeepData> upkeeps))
                {
                    for (int k = 0; k < upkeeps.Length; k++)
                    {
                        ServiceUpkeepData u = upkeeps[k];
                        if (u.m_Upkeep.m_Resource != Game.Economy.Resource.Money)
                            continue;
                        upkeepWas = u.m_Upkeep.m_Amount;
                        u.m_Upkeep.m_Amount = d.Upkeep;
                        upkeeps[k] = u;
                        break;
                    }
                }
                if (upkeepWas >= 0 && EntityManager.TryGetComponent(prefab, out ConsumptionData consumption))
                {
                    consumption.m_Upkeep = d.Upkeep;   // the editor's and the dev panel's readers
                    EntityManager.SetComponentData(prefab, consumption);
                }
                if (d.Jobs > 0 && EntityManager.TryGetComponent(prefab, out WorkplaceData workplace))
                {
                    jobsWas = workplace.m_MaxWorkers;
                    workplace.m_MaxWorkers = d.Jobs;
                    EntityManager.SetComponentData(prefab, workplace);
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

        protected override void OnUpdate()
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
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(ResortParkRulesSystem)} EXCEPTION - resort buildings fall back to the game's park rules " +
                                  $"until the next load. Please report this stack:\n{e}");
                }
            }
        }

        private void Pass()
        {
            m_Passes++;
            bool hasParkParams = !m_ParkNotificationParamQuery.IsEmptyIgnoreFilter;
            bool hasVisitorParams = !m_VisitorNotificationParamQuery.IsEmptyIgnoreFilter;
            ParkNotificationParameterData parkParams = hasParkParams ? m_ParkNotificationParamQuery.GetSingleton<ParkNotificationParameterData>() : default;
            VisitorNotificationParameterData visitorParams =
                hasVisitorParams ? m_VisitorNotificationParamQuery.GetSingleton<VisitorNotificationParameterData>() : default;
            IconCommandBuffer icons = m_IconCommands.CreateCommandBuffer();

            int buildings = 0;
            List<Entity> dropVisitor = null;
            List<Entity> dropLeisure = null;
            using (NativeArray<Entity> parks = m_ParkQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < parks.Length; i++)
                {
                    Entity b = parks[i];
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(b).m_Prefab;
                    if (!m_OurPrefabs.Contains(prefab) || EntityManager.HasComponent<Destroyed>(b))
                        continue;
                    buildings++;

                    // P4: the depot's leisure tag off.
                    if (m_DepotPrefabs.Contains(prefab) && EntityManager.HasComponent<Game.Buildings.LeisureProvider>(b))
                    {
                        if (dropLeisure == null)
                            dropLeisure = new List<Entity>(2);
                        dropLeisure.Add(b);
                    }

                    // P1: the full pool, factor 1, the icon off.
                    ParkData parkData = EntityManager.GetComponentData<ParkData>(prefab);
                    Game.Buildings.Park park = EntityManager.GetComponentData<Game.Buildings.Park>(b);
                    if (park.m_Maintenance < parkData.m_MaintenancePool)
                    {
                        park.m_Maintenance = parkData.m_MaintenancePool;
                        EntityManager.SetComponentData(b, park);
                        m_Refilled++;
                    }
                    if (EntityManager.TryGetBuffer(b, isReadOnly: false, out DynamicBuffer<Efficiency> factors) &&
                        ParkRules.HasFactorBelowOne(factors, EfficiencyFactor.ParkMaintenance))
                    {
                        BuildingUtils.SetEfficiencyFactor(factors, EfficiencyFactor.ParkMaintenance, 1f);
                        m_FactorsReset++;
                    }
                    if (EntityManager.HasComponent<ParkNotifications>(b))
                    {
                        ParkNotifications pn = EntityManager.GetComponentData<ParkNotifications>(b);
                        if ((pn.m_Flags & ParkNotificationFlags.LowMaintenance) != 0)
                        {
                            if (hasParkParams)
                                icons.Remove(b, parkParams.m_LowMaintenanceNotificationPrefab);
                            pn.m_Flags &= ~ParkNotificationFlags.LowMaintenance;
                            EntityManager.SetComponentData(b, pn);
                            m_LowMaintCleared++;
                        }
                    }

                    // P2: the visitor icons off, then the component.
                    if (EntityManager.HasComponent<VisitorNotifications>(b))
                    {
                        VisitorNotifications vn = EntityManager.GetComponentData<VisitorNotifications>(b);
                        if (hasVisitorParams && (vn.m_Flags & VisitorNotificationFlags.NoVisitors) != 0)
                            icons.Remove(b, visitorParams.m_NoVisitorsNotificationPrefab);
                        if (hasVisitorParams && (vn.m_Flags & VisitorNotificationFlags.Crowded) != 0)
                            icons.Remove(b, visitorParams.m_CrowdedNotificationPrefab);
                        if (dropVisitor == null)
                            dropVisitor = new List<Entity>(8);
                        dropVisitor.Add(b);
                    }
                }
            }
            if (dropVisitor != null)
            {
                for (int i = 0; i < dropVisitor.Count; i++)
                    EntityManager.RemoveComponent<VisitorNotifications>(dropVisitor[i]);
                m_VisitorRemoved += dropVisitor.Count;
            }
            if (dropLeisure != null)
            {
                for (int i = 0; i < dropLeisure.Count; i++)
                    EntityManager.RemoveComponent<Game.Buildings.LeisureProvider>(dropLeisure[i]);
                m_DepotLeisureTagRemoved += dropLeisure.Count;
            }
            m_Buildings = buildings;
            if (!m_FirstPassLogged)
            {
                m_FirstPassLogged = true;
                Mod.Log.Info($"ParkRules [fix] first pass: {buildings} resort buildings; maintenance refilled {m_Refilled}, factor reset " +
                             $"{m_FactorsReset}, Low maintenance cleared {m_LowMaintCleared}, visitor icons component removed {m_VisitorRemoved}, depot leisure tag removed {m_DepotLeisureTagRemoved}");
            }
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
