// Once per load, the Ski Bus Depot gets the parts of a bus depot of the base game, which its prefab file does not have:
// - on its prefab: TransportDepotData, the archetype of new depots, and the link that opens bus stops and bus lines (UnlockOnBuildData).
// - on every depot that stands in the save: each part it lacks (SkiDepotRules.Missing). A complete depot is not touched.
// Load-bearing: Deserialize, after RequiredComponentSystem. The unlock count (ModificationEnd) and the first depot tick come later.
// Logs: "created", one "BusDepot [parts]" line per load, a warning without the prefab or the requirement, "!!!" on a throw.
// Mod.cs: UpdateAfter<SkiDepotPartsSystem, Game.Serialization.RequiredComponentSystem>(Deserialize).
// Engine notes: EngineNotes/SkiDepotPartsSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Parts = SkiResortMod.Systems.SkiDepotRules.Parts;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDepotPartsSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_BuildingPrefabs, m_Requirements, m_Standing;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_BuildingPrefabs = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<ObjectData>());
            // Both parts are asked for here: ObjectBuiltRequirementSystem reads them on a linked entity without a check.
            m_Requirements = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectBuiltRequirementData>(),
                ComponentType.ReadOnly<UnlockRequirementData>());
            m_Standing = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Buildings.Park>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            Mod.Log.Info($"{nameof(SkiDepotPartsSystem)} created");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiDepotPartsSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            for (int i = 0; i < SkiCatalog.Depots.Count; i++)
            {
                string name = SkiCatalog.Depots[i].Prefab;
                try
                {
                    Entity prefab = PrefabLookup.Resolve(m_PrefabSystem, m_BuildingPrefabs, nameof(BuildingPrefab), name);
                    if (prefab == Entity.Null)
                    {
                        Mod.Log.Warn($"BusDepot [parts]: prefab {name} not found; it stays without buses");
                        continue;
                    }
                    string onPrefab = CompletePrefab(prefab);
                    string link = LinkRequirement(prefab);
                    int given = CompleteStanding(prefab, out int standing);
                    Mod.Log.Info($"BusDepot [parts]: {name}: {given} of {standing} standing depots given the bus depot parts; prefab {onPrefab}; {link}");
                }
                catch (Exception e)
                {
                    Mod.Log.Error($"!!! BusDepot [parts]: {name}: the bus depot parts could not be set; the depot supplies no buses this load:\n{e}");
                }
            }
        }

        /// <summary>The depot numbers on the prefab entity and the depot parts in the archetype of new buildings. Prefab entities outlive a load,
        /// so a later load finds both.</summary>
        private string CompletePrefab(Entity prefab)
        {
            var data = new TransportDepotData
            {
                m_TransportType = TransportType.Bus, m_EnergyTypes = EnergyTypes.Fuel, m_SizeClass = SizeClass.Large,
                m_VehicleCapacity = SkiDepotRules.Vehicles, m_MaintenanceDuration = SkiDepotRules.MaintenanceDuration,
            };
            bool had = EntityManager.HasComponent<TransportDepotData>(prefab);
            if (had)
                EntityManager.SetComponentData(prefab, data);
            else
                EntityManager.AddComponentData(prefab, data);

            ObjectData objects = EntityManager.GetComponentData<ObjectData>(prefab);
            EntityArchetype full = PrefabLookup.WithTypes(EntityManager, objects.m_Archetype, PartTypes(Parts.All), out int added);
            if (!full.Valid)
                return $"{SkiDepotRules.Vehicles} buses, archetype NOT changed (a depot built now gets its parts at the next load)";
            if (added > 0)
            {
                objects.m_Archetype = full;
                EntityManager.SetComponentData(prefab, objects);
            }
            return $"{SkiDepotRules.Vehicles} buses {(had ? "already set" : "set")}, {added} archetype parts added";
        }

        /// <summary>A standing Ski Bus Depot meets the base game's requirement "a bus depot stands", as BusDepot01 does.</summary>
        private string LinkRequirement(Entity prefab)
        {
            Entity requirement = PrefabLookup.Resolve(m_PrefabSystem, m_Requirements, nameof(ObjectBuiltRequirementPrefab), SkiDepotRules.RequirementName);
            // The resolver's fast path does not go through the query, so the two parts are checked again.
            if (requirement == Entity.Null || !EntityManager.HasComponent<ObjectBuiltRequirementData>(requirement) ||
                !EntityManager.HasComponent<UnlockRequirementData>(requirement))
            {
                Mod.Log.Warn($"BusDepot [parts]: the requirement '{SkiDepotRules.RequirementName}' was not found; only a bus depot of the base game opens bus stops and lines");
                return "no unlock link";
            }
            DynamicBuffer<UnlockOnBuildData> unlocks = EntityManager.HasBuffer<UnlockOnBuildData>(prefab)
                ? EntityManager.GetBuffer<UnlockOnBuildData>(prefab)
                : EntityManager.AddBuffer<UnlockOnBuildData>(prefab);
            for (int i = 0; i < unlocks.Length; i++)
                if (unlocks[i].m_Entity == requirement)
                    return "unlock link already set";
            unlocks.Add(new UnlockOnBuildData { m_Entity = requirement });
            return "unlock link set";
        }

        /// <summary>The missing parts of every depot of <paramref name="prefab"/> that stands. Returns the number of depots that lacked one.</summary>
        private int CompleteStanding(Entity prefab, out int standing)
        {
            standing = 0;
            var lacking = new List<(Entity Depot, Parts Missing)>();
            using (NativeArray<Entity> entities = m_Standing.ToEntityArray(Allocator.Temp))
            using (NativeArray<PrefabRef> prefabs = m_Standing.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (prefabs[i].m_Prefab != prefab)
                        continue;
                    standing++;
                    Entity depot = entities[i];
                    Parts missing = SkiDepotRules.Missing(EntityManager.HasComponent<Game.Buildings.TransportDepot>(depot), EntityManager.HasBuffer<ServiceDispatch>(depot),
                        EntityManager.HasBuffer<OwnedVehicle>(depot), EntityManager.HasBuffer<Efficiency>(depot));
                    if (missing != Parts.None)
                        lacking.Add((depot, missing));
                }
            }
            foreach ((Entity depot, Parts missing) in lacking)
                foreach (ComponentType part in PartTypes(missing))
                    EntityManager.AddComponent(depot, part);
            return lacking.Count;
        }

        private static List<ComponentType> PartTypes(Parts parts)
        {
            var types = new List<ComponentType>(4);
            if ((parts & Parts.Depot) != 0)
                types.Add(ComponentType.ReadWrite<Game.Buildings.TransportDepot>());
            if ((parts & Parts.Dispatch) != 0)
                types.Add(ComponentType.ReadWrite<ServiceDispatch>());
            if ((parts & Parts.Vehicles) != 0)
                types.Add(ComponentType.ReadWrite<OwnedVehicle>());
            if ((parts & Parts.Efficiency) != 0)
                types.Add(ComponentType.ReadWrite<Efficiency>());
            return types;
        }
    }
}
